using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PingRoster
{
    /// <summary>
    /// Snapshot of scan counters reported back to the UI during a sweep.
    /// </summary>
    public sealed class ScanProgressInfo
    {
        public int ScannedCount { get; set; }
        public int TotalCount { get; set; }
        public int OnlineCount { get; set; }
        public int OfflineCount { get; set; }
        public string CurrentIp { get; set; }
    }

    /// <summary>
    /// Result of probing a single IPv4 host via ICMP Echo.
    /// </summary>
    public sealed class SinglePingOutcome
    {
        public bool Success { get; set; }
        public long RoundtripTime { get; set; }
        public int Ttl { get; set; }
        public string StatusDescription { get; set; }
    }

    /// <summary>
    /// Executes bounded-concurrency asynchronous ICMP echo scans and enriches
    /// responding local hosts with MAC addresses (via SendARP) and reverse DNS hostnames.
    /// </summary>
    public sealed class NetworkScanner
    {
        private static readonly byte[] ProbePayload = Encoding.ASCII.GetBytes("PingRosterProbeBuffer12345678901");

        // Native Windows IP Helper API used to resolve Ethernet MAC addresses on the
        // local broadcast domain without requiring elevated privileges.
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int SendARP(int destIp, int srcIp, byte[] macAddr, ref int physicalAddrLen);

        /// <summary>
        /// Scans all target IPv4 addresses concurrently up to <paramref name="maxConcurrency"/>,
        /// invoking callbacks as pings complete and background enrichment finishes.
        /// </summary>
        public async Task RunScanAsync(
            IList<IPAddress> targets,
            int timeoutMs,
            int maxConcurrency,
            int attempts,
            bool resolveHostnames,
            Action<IPAddress, SinglePingOutcome> onHostCompleted,
            Action<ScanProgressInfo> onProgress,
            Action<IPAddress, string, string> onEnrichmentReady,
            CancellationToken cancellationToken)
        {
            if (targets == null || targets.Count == 0)
            {
                return;
            }

            if (timeoutMs < 100) timeoutMs = 100;
            if (maxConcurrency < 1) maxConcurrency = 1;
            if (attempts < 1) attempts = 1;

            int total = targets.Count;
            int scanned = 0;
            int online = 0;
            int offline = 0;

            // Keep ICMP probe concurrency separate from reverse-DNS/ARP enrichment so
            // slow DNS lookups never stall the main ping sweep.
            var pingSemaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);
            var enrichSemaphore = new SemaphoreSlim(16, 16);
            var tasks = new List<Task>(total);
            var enrichTasks = new List<Task>();
            var enrichLock = new object();

            bool cancelled = false;
            try
            {
                try
                {
                    for (int i = 0; i < targets.Count; i++)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            cancelled = true;
                            break;
                        }

                        var ip = targets[i];
                        await pingSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

                        var task = Task.Run(async delegate
                        {
                            try
                            {
                                var outcome = await PingSingleAsync(ip, timeoutMs, attempts, cancellationToken).ConfigureAwait(false);
                                if (cancellationToken.IsCancellationRequested)
                                {
                                    return;
                                }

                                int currentScanned = Interlocked.Increment(ref scanned);
                                int currentOnline;
                                int currentOffline;

                                if (outcome.Success)
                                {
                                    currentOnline = Interlocked.Increment(ref online);
                                    currentOffline = Volatile.Read(ref offline);
                                }
                                else
                                {
                                    currentOffline = Interlocked.Increment(ref offline);
                                    currentOnline = Volatile.Read(ref online);
                                }

                                if (onHostCompleted != null)
                                {
                                    onHostCompleted(ip, outcome);
                                }

                                if (onProgress != null)
                                {
                                    onProgress(new ScanProgressInfo
                                    {
                                        ScannedCount = currentScanned,
                                        TotalCount = total,
                                        OnlineCount = currentOnline,
                                        OfflineCount = currentOffline,
                                        CurrentIp = ip.ToString()
                                    });
                                }

                                if (outcome.Success && onEnrichmentReady != null)
                                {
                                    var enrichTask = EnrichHostAsync(ip, resolveHostnames, enrichSemaphore, onEnrichmentReady, cancellationToken);
                                    lock (enrichLock)
                                    {
                                        enrichTasks.Add(enrichTask);
                                    }
                                }
                            }
                            finally
                            {
                                pingSemaphore.Release();
                            }
                        }, cancellationToken);

                        tasks.Add(task);
                    }

                    await Task.WhenAll(tasks).ConfigureAwait(false);

                    List<Task> pendingEnrich;
                    lock (enrichLock)
                    {
                        pendingEnrich = new List<Task>(enrichTasks);
                    }
                    if (pendingEnrich.Count > 0)
                    {
                        await Task.WhenAll(pendingEnrich).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }

                // Await already-launched tasks before disposing semaphores in finally.
                if (cancelled && tasks.Count > 0)
                {
                    try { await Task.WhenAll(tasks).ConfigureAwait(false); }
                    catch { }
                }
            }
            finally
            {
                pingSemaphore.Dispose();
                enrichSemaphore.Dispose();
            }
        }

        /// <summary>
        /// Sends up to <paramref name="attempts"/> ICMP echo requests to a single host
        /// and returns immediately upon the first successful reply.
        /// </summary>
        public async Task<SinglePingOutcome> PingSingleAsync(IPAddress ip, int timeoutMs, int attempts, CancellationToken cancellationToken)
        {
            var options = new PingOptions(128, false);
            SinglePingOutcome lastOutcome = new SinglePingOutcome
            {
                Success = false,
                RoundtripTime = -1,
                Ttl = 0,
                StatusDescription = "Timed Out"
            };

            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                // .NET Framework's Ping instance is not safe for concurrent reuse across
                // probes, so allocate one per probe. Disposing the CancellationTokenRegistration
                // before disposing Ping guarantees SendAsyncCancel never touches a disposed instance.
                using (var ping = new Ping())
                using (cancellationToken.Register(delegate
                {
                    try { ping.SendAsyncCancel(); }
                    catch { }
                }))
                {
                    try
                    {
                        var reply = await ping.SendPingAsync(ip, timeoutMs, ProbePayload, options).ConfigureAwait(false);
                        // Only IPStatus.Success confirms the target actually answered; local stack
                        // failures can surface as DestinationHostUnreachable when ARP fails.
                        if (reply != null && reply.Status == IPStatus.Success)
                        {
                            return new SinglePingOutcome
                            {
                                Success = true,
                                RoundtripTime = reply.RoundtripTime,
                                Ttl = reply.Options != null ? reply.Options.Ttl : 0,
                                StatusDescription = "Online"
                            };
                        }
                        if (reply != null)
                        {
                            lastOutcome.StatusDescription = FormatStatus(reply.Status);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (PingException)
                    {
                        lastOutcome.StatusDescription = "Error";
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                }
            }

            return lastOutcome;
        }

        /// <summary>
        /// Asynchronously resolves the local ARP MAC address and reverse-DNS hostname
        /// for a responding IP under a bounded concurrency limiter.
        /// </summary>
        public async Task EnrichHostAsync(
            IPAddress ip,
            bool resolveHostname,
            SemaphoreSlim limiter,
            Action<IPAddress, string, string> onEnrichmentReady,
            CancellationToken cancellationToken)
        {
            bool acquired = false;
            try
            {
                await limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
                acquired = true;

                string mac = await Task.Run(delegate { return TryGetMacAddress(ip); }, cancellationToken).ConfigureAwait(false);
                string host = "—";

                if (resolveHostname && !cancellationToken.IsCancellationRequested)
                {
                    host = await TryResolveHostnameAsync(ip, cancellationToken).ConfigureAwait(false);
                }

                if (!cancellationToken.IsCancellationRequested && onEnrichmentReady != null)
                {
                    onEnrichmentReady(ip, host, mac);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
            finally
            {
                if (acquired)
                {
                    limiter.Release();
                }
            }
        }

        /// <summary>
        /// Queries the local ARP table via SendARP for an IPv4 host on the same subnet.
        /// Returns "—" for routed/remote addresses where Layer-2 ARP is unavailable.
        /// </summary>
        public static string TryGetMacAddress(IPAddress ip)
        {
            try
            {
                byte[] ipBytes = ip.GetAddressBytes();
                if (ipBytes.Length != 4) return "—";

                int destIp = BitConverter.ToInt32(ipBytes, 0);
                byte[] macAddr = new byte[6];
                int macLen = macAddr.Length;
                int res = SendARP(destIp, 0, macAddr, ref macLen);
                if (res == 0 && macLen == 6)
                {
                    return string.Format("{0:X2}:{1:X2}:{2:X2}:{3:X2}:{4:X2}:{5:X2}",
                        macAddr[0], macAddr[1], macAddr[2], macAddr[3], macAddr[4], macAddr[5]);
                }
            }
            catch
            {
            }
            return "—";
        }

        /// <summary>
        /// Performs a PTR reverse-DNS lookup capped at 1.8 seconds so missing PTR records
        /// do not hang background enrichment.
        /// </summary>
        public static async Task<string> TryResolveHostnameAsync(IPAddress ip, CancellationToken cancellationToken)
        {
            try
            {
                var dnsTask = Dns.GetHostEntryAsync(ip);
                var timeoutTask = Task.Delay(1800, cancellationToken);
                var completed = await Task.WhenAny(dnsTask, timeoutTask).ConfigureAwait(false);
                if (completed == dnsTask)
                {
                    var entry = await dnsTask.ConfigureAwait(false);
                    if (entry != null && !string.IsNullOrWhiteSpace(entry.HostName))
                    {
                        string name = entry.HostName.Trim();
                        // Ignore echoes where GetHostEntryAsync falls back to returning the IP string itself.
                        if (!string.Equals(name, ip.ToString(), StringComparison.OrdinalIgnoreCase))
                        {
                            return name;
                        }
                    }
                }
            }
            catch
            {
            }
            return "—";
        }

        private static string FormatStatus(IPStatus status)
        {
            switch (status)
            {
                case IPStatus.TimedOut: return "Timed Out";
                case IPStatus.DestinationHostUnreachable: return "Host Unreachable";
                case IPStatus.DestinationNetworkUnreachable: return "Network Unreachable";
                case IPStatus.TtlExpired: return "TTL Expired";
                default: return "No Response";
            }
        }
    }
}
