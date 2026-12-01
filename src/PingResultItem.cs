using System.ComponentModel;

namespace PingRoster
{
    /// <summary>
    /// Observable DataGrid row model representing a scanned host. Implements
    /// INotifyPropertyChanged so asynchronous hostname/MAC enrichment and single-row
    /// re-pings update the table smoothly in place.
    /// </summary>
    public sealed class PingResultItem : INotifyPropertyChanged
    {
        private int _index;
        private string _ipAddress;
        private uint _ipNumeric;
        private string _statusText;
        private bool _isOnline;
        private long _latencyMs;
        private string _latencyDisplay;
        private string _latencyLevel;
        private string _ttlDisplay;
        private string _hostname;
        private string _macAddress;
        private string _respondedAt;

        public event PropertyChangedEventHandler PropertyChanged;

        public int Index
        {
            get { return _index; }
            set { if (_index != value) { _index = value; OnPropertyChanged("Index"); } }
        }

        public string IpAddress
        {
            get { return _ipAddress; }
            set { if (_ipAddress != value) { _ipAddress = value; OnPropertyChanged("IpAddress"); } }
        }

        /// <summary>
        /// Unsigned 32-bit IPv4 key used as SortMemberPath so sorting by IP Address
        /// orders addresses numerically (e.g., .2 before .10) rather than lexicographically.
        /// </summary>
        public uint IpNumeric
        {
            get { return _ipNumeric; }
            set { if (_ipNumeric != value) { _ipNumeric = value; OnPropertyChanged("IpNumeric"); } }
        }

        public string StatusText
        {
            get { return _statusText; }
            set { if (_statusText != value) { _statusText = value; OnPropertyChanged("StatusText"); } }
        }

        public bool IsOnline
        {
            get { return _isOnline; }
            set { if (_isOnline != value) { _isOnline = value; OnPropertyChanged("IsOnline"); } }
        }

        public long LatencyMs
        {
            get { return _latencyMs; }
            set { if (_latencyMs != value) { _latencyMs = value; OnPropertyChanged("LatencyMs"); } }
        }

        public string LatencyDisplay
        {
            get { return _latencyDisplay; }
            set { if (_latencyDisplay != value) { _latencyDisplay = value; OnPropertyChanged("LatencyDisplay"); } }
        }

        /// <summary>
        /// Discrete latency tier ("Fast", "Medium", "Slow", "Offline") consumed by
        /// XAML DataTriggers to color-code RTT values.
        /// </summary>
        public string LatencyLevel
        {
            get { return _latencyLevel; }
            set { if (_latencyLevel != value) { _latencyLevel = value; OnPropertyChanged("LatencyLevel"); } }
        }

        public string TtlDisplay
        {
            get { return _ttlDisplay; }
            set { if (_ttlDisplay != value) { _ttlDisplay = value; OnPropertyChanged("TtlDisplay"); } }
        }

        public string Hostname
        {
            get { return _hostname; }
            set { if (_hostname != value) { _hostname = value; OnPropertyChanged("Hostname"); } }
        }

        public string MacAddress
        {
            get { return _macAddress; }
            set { if (_macAddress != value) { _macAddress = value; OnPropertyChanged("MacAddress"); } }
        }

        public string RespondedAt
        {
            get { return _respondedAt; }
            set { if (_respondedAt != value) { _respondedAt = value; OnPropertyChanged("RespondedAt"); } }
        }

        private void OnPropertyChanged(string propertyName)
        {
            var handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }
    }
}
