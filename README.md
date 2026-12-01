# PingRoster

[English](#english) · [Türkçe](#türkçe)

> **AI Attribution / Yapay Zeka Notu:** This project—including its source code, UI design, build scripts, and documentation—was built with Artificial Intelligence (AI).
> Bu proje; kaynak kodları, arayüz tasarımı, derleme betikleri ve dokümantasyonu dahil olmak üzere **yapay zeka (AI)** ile geliştirilmiştir.

![PingRoster Preview](docs/preview.png)

> **Download Link / İndirme Linki:** **[Download PingRoster.exe (v1.0.0)](https://github.com/rMustafaOzdogan/PingRoster/releases/download/v1.0.0/PingRoster.exe)**

---

## English

**PingRoster** is a lightweight, single-file **portable Windows IP & IP range ping utility** with a clean light-mode WPF interface. Built strictly against the built-in Windows .NET Framework 4.x (`csc.exe` + WPF), it compiles into a single ~170 KB `.exe` with **zero external dependencies** and **no installation required**.

### Download

- **Download Link (Portable Windows Executable):** **[Download PingRoster.exe (v1.0.0)](https://github.com/rMustafaOzdogan/PingRoster/releases/download/v1.0.0/PingRoster.exe)** — Direct download (~170 KB, no installation required). Also available on the [GitHub Releases](https://github.com/rMustafaOzdogan/PingRoster/releases/tag/v1.0.0) page.

### Features

- **Single Portable Executable:** No installer, no external DLLs, no registry writes—copy `PingRoster.exe` anywhere and run.
- **Modern Light UI:** Clean Fluent-inspired light theme with Windows 11 DWM light titlebar integration, Per-Monitor V2 DPI scaling, resizable table columns, and live KPI summary cards.
- **Flexible IP & Range Parsing:**
  | Format | Example | Description |
  | --- | --- | --- |
  | Single IP | `192.168.1.1` | Ping a single host |
  | Multiple IPs | `8.8.8.8, 1.1.1.1` | Comma, semicolon, space, or newline separated |
  | Short Range | `192.168.1.1-254` | Pings `.1` through `.254` |
  | Full Range | `192.168.1.1 - 192.168.2.50` | Arbitrary IPv4 range (up to 65,536 IPs) |
  | CIDR Subnet | `192.168.1.0/24` | Pings usable hosts in `/16`–`/32` subnets |
  | Wildcard | `192.168.1.*` | Pings `.1` through `.254` |
- **Local Subnet Auto-Detect:** One-click **Fill Local Network** detects active IPv4 adapters and populates the local subnet range.
- **Fast Asynchronous Engine:** Configurable timeout (`500–3000 ms`), concurrency (`32–256`), and retries (`1x–2x`), with non-blocking reverse-DNS hostname lookup and local LAN MAC discovery (`SendARP`).
- **IP-Synchronized Results Table:**
  - Displays responding hosts in real time by default (optional toggle to include offline hosts).
  - Rows and `#` indices stay synchronized in ascending numeric IP order regardless of reply arrival order.
  - Resizable columns, numeric sorting, live search filter (IP, hostname, MAC), and color-coded RTT values.
  - Copy visible IPs to clipboard, export to Excel-friendly UTF-8 CSV, double-click to re-ping a host, or open HTTP/HTTPS in the default browser via the context menu.

### Requirements

- **To Run:** Windows 10 or Windows 11 (uses the pre-installed .NET Framework 4.x runtime).
- **To Build from Source:** No Visual Studio or extra SDK needed—uses the built-in `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` compiler.

### Build from Source

Run the batch script (or PowerShell script) from the repository root:

```bat
build.bat
```

Or via PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This compiles all sources in `src/` (embedding `MainWindow.xaml`, `app.ico`, and `app.manifest`) into a single portable `PingRoster.exe`.

---

## Türkçe

**PingRoster**, sade ve aydınlık temalı modern WPF arayüzüne sahip, tek dosyadan oluşan **taşınabilir (portable) bir Windows IP ve IP aralığı ping aracıdır**. Yalnızca Windows ile birlikte yerleşik gelen `.NET Framework 4.x` (`csc.exe` + WPF) kullanılarak derlenir; **harici bağımlılık içermez** ve **kurulum gerektirmez** (~170 KB tek `.exe`).

### İndirme

- **İndirme Linki (Taşınabilir Windows .exe):** **[PingRoster.exe İndir (v1.0.0)](https://github.com/rMustafaOzdogan/PingRoster/releases/download/v1.0.0/PingRoster.exe)** — Doğrudan indirme bağlantısı (~170 KB, kurulum gerektirmez). Ayrıca [GitHub Releases](https://github.com/rMustafaOzdogan/PingRoster/releases/tag/v1.0.0) sayfasından da ulaşabilirsiniz.

### Özellikler

- **Tek Dosya Portable Yapı:** Kurulum, harici DLL veya kayıt defteri ayarı gerektirmez; `PingRoster.exe` dosyasını istediğiniz yere kopyalayıp doğrudan çalıştırabilirsiniz.
- **Modern Aydınlık Arayüz:** Windows 11 DWM açık başlık çubuğu uyumu, Per-Monitor V2 DPI ölçekleme, genişliği değiştirilebilir tablo sütunları ve canlı özet (KPI) kartları ile Fluent esintili temiz tasarım.
- **Esnek IP ve Aralık Desteği:**
  | Format | Örnek | Açıklama |
  | --- | --- | --- |
  | Tek IP | `192.168.1.1` | Tek bir hedefe ping atar |
  | Çoklu IP | `8.8.8.8, 1.1.1.1` | Virgül, noktalı virgül, boşluk veya satır ile ayrılmış IP'ler |
  | Kısa Aralık | `192.168.1.1-254` | `.1` ile `.254` arasına ping atar |
  | Tam Aralık | `192.168.1.1 - 192.168.2.50` | Başlangıç–bitiş IPv4 aralığı (en fazla 65.536 IP) |
  | CIDR Alt Ağ | `192.168.1.0/24` | `/16`–`/32` alt ağlarındaki kullanılabilir hostlara ping atar |
  | Joker Karakter | `192.168.1.*` | `.1` ile `.254` arasına ping atar |
- **Yerel Ağı Otomatik Algılama:** **Fill Local Network** düğmesi aktif IPv4 ağ bağdaştırıcılarını algılar ve yerel alt ağ aralığını tek tıkla doldurur.
- **Hızlı Asenkron Ping Motoru:** Ayarlanabilir zaman aşımı (`500–3000 ms`), eşzamanlılık (`32–256`) ve deneme sayısı (`1x–2x`); ana taramayı bekletmeden arka planda ters DNS (Hostname) ve yerel ağ MAC adresi (`SendARP`) çözümlemesi.
- **IP Sırasıyla Senkronize Sonuç Tablosu:**
  - Varsayılan olarak yalnızca cevap veren cihazları anlık olarak listeler (istenirse *Show Offline Hosts* seçeneğiyle yanıt vermeyenler de gösterilebilir).
  - Yanıtlar farklı sıralarda gelse bile tablo satırları ve `#` sıra numaraları sayısal IP sırasıyla senkronize kalır.
  - Sürüklenerek genişliği ayarlanabilen sütunlar, sayısal sıralama, canlı arama filtresi (IP, Hostname, MAC) ve gecikmeye göre renkli gösterim.
  - Listedeki IP'leri panoya kopyalama, Excel uyumlu UTF-8 CSV dışa aktarma, satıra çift tıklayarak yeniden ping atma ve sağ tık menüsüyle tarayıcıda HTTP/HTTPS açma.

### Gereksinimler

- **Çalıştırmak İçin:** Windows 10 veya Windows 11 (sistemde hazır bulunan .NET Framework 4.x çalışma zamanını kullanır).
- **Kaynak Koddan Derlemek İçin:** Visual Studio veya ek SDK gerekmez; Windows içindeki `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` derleyicisini kullanır.

### Kaynak Koddan Derleme

Proje kök dizininde `build.bat` dosyasını çalıştırabilirsiniz:

```bat
build.bat
```

Veya PowerShell üzerinden:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Bu komut `src/` altındaki tüm dosyaları (`MainWindow.xaml`, `app.ico` ve `app.manifest` gömülü olarak) tek bir taşınabilir `PingRoster.exe` dosyası halinde derler.

---

## Project Structure / Proje Yapısı

```text
PingRoster/
├── .github/workflows/
│   └── build.yml               # CI build & smoke test workflow / CI derleme ve test akışı
├── docs/
│   └── preview.png             # Application screenshot / Uygulama ekran görüntüsü
├── src/
│   ├── app.ico                 # Multi-resolution application icon / Çoklu çözünürlüklü uygulama simgesi
│   ├── app.manifest            # AsInvoker elevation & PerMonitorV2 DPI manifest / DPI ve izin bildirimi
│   ├── IpParser.cs             # IPv4/range/CIDR/wildcard parser & subnet detector / IP ayrıştırıcı
│   ├── MainWindow.xaml         # Light Fluent-inspired WPF layout & styles / Aydınlık WPF arayüzü
│   ├── MainWindowController.cs # UI controller, batching, filtering & CSV export / Arayüz denetleyicisi
│   ├── NetworkScanner.cs       # Async ICMP ping engine, SendARP & reverse DNS / Asenkron ping motoru
│   ├── PingResultItem.cs       # Observable result row model / Tablo satır modeli
│   └── Program.cs              # Application entry point & assembly metadata / Giriş noktası
├── build.bat                   # One-click Windows build wrapper / Tek tıkla derleme betiği
├── build.ps1                   # Build script using built-in Windows csc.exe / PowerShell derleme betiği
├── LICENSE                     # MIT License / MIT Lisansı
└── README.md
```

## License / Lisans

This project is licensed under the [MIT License](LICENSE).
Bu proje [MIT Lisansı](LICENSE) ile lisanslanmıştır.
