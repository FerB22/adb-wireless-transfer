using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace InstaladorAPKWiFi
{
    static class WinNative
    {
        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateSolidBrush(int crColor);

        [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")]
        private static extern IntPtr SetClassLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        public static void SetDarkTitleBar(IntPtr hwnd, bool enabled)
        {
            if (hwnd == IntPtr.Zero) return;
            int val = enabled ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref val, sizeof(int));
            DwmSetWindowAttribute(hwnd, 19, ref val, sizeof(int));
        }

        public static void SetWindowClassBackground(IntPtr hwnd, int bgrColor)
        {
            if (hwnd == IntPtr.Zero) return;
            IntPtr brush = CreateSolidBrush(bgrColor);
            SetClassLongPtr64(hwnd, -10, brush);
        }

        public static void SetCloak(IntPtr hwnd, bool cloak)
        {
            if (hwnd == IntPtr.Zero) return;
            int val = cloak ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 13, ref val, sizeof(int));
        }
    }

    class AdbResult
    {
        public int ExitCode;
        public string Output;
    }

    class DeviceInfo
    {
        public string Serial;
        public string Label;
    }

    public class Program
    {
        private const string PlaceholderManual = "Conexión manual (ej. 192.168.1.45:38491)";
        private const string RemoteTmpApk = "/data/local/tmp/temp_install_wifi.apk";
        private static readonly CultureInfo EsCulture = CultureInfo.GetCultureInfo("es-ES");

        private static string _adbExe;
        private static string _connectedSerial;
        private static bool _isBusy;
        private static bool _isDarkMode = true;
        private static bool _isChecking;

        private static Window _window;
        private static TextBlock _txtWifiInfo;
        private static Button _btnTheme;
        private static TabControl _mainTabs;
        private static Ellipse _statusDot;
        private static TextBlock _statusTitle;
        private static TextBlock _statusSub;
        private static Button _btnRefresh;
        private static TextBox _txtManualConn;
        private static Button _btnManualConn;
        private static Border _dropZone;
        private static Button _btnPickApk;
        private static StackPanel _progressPanel;
        private static TextBlock _txtProgressLabel;
        private static TextBlock _txtProgressPct;
        private static ProgressBar _installProgress;
        private static TextBox _txtLog;
        private static TextBox _txtPairEndpoint;
        private static Button _btnDetectPair;
        private static TextBox _txtPairCode;
        private static Button _btnPairNow;
        private static TextBlock _txtPairResult;

        private static readonly Queue<string> _apkQueue = new Queue<string>();
        private static Process _activeProcess;
        private static string _activePhase = "";
        private static string _activeApkName = "";
        private static long _activeTotalBytes = 1;
        private static Stopwatch _activeStopwatch;
        private static DispatcherTimer _pollTimer;
        private static DispatcherTimer _radarTimer;

        [STAThread]
        public static void Main(string[] args)
        {
            _adbExe = ResolveAdbPath();

            var app = new Application();
            app.DispatcherUnhandledException += (s, exArgs) =>
            {
                exArgs.Handled = true;
                try
                {
                    if (_txtLog != null)
                    {
                        WriteLog("Error inesperado en la interfaz: " + exArgs.Exception.Message);
                    }
                }
                catch { }
            };

            _window = (Window)XamlReader.Parse(GetXaml());

            string iconPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app_icon.ico");
            if (File.Exists(iconPath))
            {
                _window.Icon = BitmapFrame.Create(new Uri(iconPath, UriKind.Absolute));
            }

            BindControls();
            SetupEvents(args);

            app.Run(_window);
        }

        private static string ResolveAdbPath()
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    string candidate = System.IO.Path.Combine(dir.Trim(), "adb.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string sdkAdb = System.IO.Path.Combine(localApp, @"Android\Sdk\platform-tools\adb.exe");
            return File.Exists(sdkAdb) ? sdkAdb : null;
        }

        private static void BindControls()
        {
            _txtWifiInfo = (TextBlock)_window.FindName("TxtWifiInfo");
            _btnTheme = (Button)_window.FindName("BtnTheme");
            _mainTabs = (TabControl)_window.FindName("MainTabs");
            _statusDot = (Ellipse)_window.FindName("StatusDot");
            _statusTitle = (TextBlock)_window.FindName("StatusTitle");
            _statusSub = (TextBlock)_window.FindName("StatusSub");
            _btnRefresh = (Button)_window.FindName("BtnRefresh");
            _txtManualConn = (TextBox)_window.FindName("TxtManualConnect");
            _btnManualConn = (Button)_window.FindName("BtnManualConnect");
            _dropZone = (Border)_window.FindName("DropZone");
            _btnPickApk = (Button)_window.FindName("BtnPickApk");
            _progressPanel = (StackPanel)_window.FindName("ProgressPanel");
            _txtProgressLabel = (TextBlock)_window.FindName("TxtProgressLabel");
            _txtProgressPct = (TextBlock)_window.FindName("TxtProgressPct");
            _installProgress = (ProgressBar)_window.FindName("InstallProgress");
            _txtLog = (TextBox)_window.FindName("TxtLog");
            _txtPairEndpoint = (TextBox)_window.FindName("TxtPairEndpoint");
            _btnDetectPair = (Button)_window.FindName("BtnDetectPair");
            _txtPairCode = (TextBox)_window.FindName("TxtPairCode");
            _btnPairNow = (Button)_window.FindName("BtnPairNow");
            _txtPairResult = (TextBlock)_window.FindName("TxtPairResult");
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        }

        private static void ApplyTitleBarTheme(bool dark)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                WinNative.SetDarkTitleBar(hwnd, dark);
            }
            catch { }
        }

        private static void SetTheme(bool dark)
        {
            _isDarkMode = dark;
            if (dark)
            {
                _window.Resources["BgWindow"] = BrushFromHex("#141416");
                _window.Resources["BgCard"] = BrushFromHex("#1C1C1F");
                _window.Resources["BgInput"] = BrushFromHex("#151518");
                _window.Resources["BgSubtle"] = BrushFromHex("#26262A");
                _window.Resources["BorderCol"] = BrushFromHex("#2E2E33");
                _window.Resources["TextPrimary"] = BrushFromHex("#F5F5F7");
                _window.Resources["TextSecondary"] = BrushFromHex("#8E8E93");
                _window.Resources["DropBg"] = BrushFromHex("#18181B");
                _window.Resources["DropHoverBg"] = BrushFromHex("#1B2638");
                _window.Resources["DropBorder"] = BrushFromHex("#323238");
                _window.Resources["AccentBrush"] = BrushFromHex("#0A84FF");
                _window.Resources["AccentHover"] = BrushFromHex("#0070E0");
                _window.Resources["ProgressBg"] = BrushFromHex("#2A2A2F");
                _window.Resources["ScrollThumb"] = BrushFromHex("#3A3A40");
                _window.Resources["ScrollThumbHover"] = BrushFromHex("#52525A");
                _btnTheme.Content = "Modo claro";
            }
            else
            {
                _window.Resources["BgWindow"] = BrushFromHex("#F5F5F7");
                _window.Resources["BgCard"] = BrushFromHex("#FFFFFF");
                _window.Resources["BgInput"] = BrushFromHex("#FAFAFC");
                _window.Resources["BgSubtle"] = BrushFromHex("#EBEBF0");
                _window.Resources["BorderCol"] = BrushFromHex("#D8D8DE");
                _window.Resources["TextPrimary"] = BrushFromHex("#1D1D1F");
                _window.Resources["TextSecondary"] = BrushFromHex("#6E6E73");
                _window.Resources["DropBg"] = BrushFromHex("#FAFAFC");
                _window.Resources["DropHoverBg"] = BrushFromHex("#EAF3FF");
                _window.Resources["DropBorder"] = BrushFromHex("#D1D1D6");
                _window.Resources["AccentBrush"] = BrushFromHex("#007AFF");
                _window.Resources["AccentHover"] = BrushFromHex("#0062CC");
                _window.Resources["ProgressBg"] = BrushFromHex("#E5E5EA");
                _window.Resources["ScrollThumb"] = BrushFromHex("#C7C7CC");
                _window.Resources["ScrollThumbHover"] = BrushFromHex("#AEAEB2");
                _btnTheme.Content = "Modo oscuro";
            }

            ApplyTitleBarTheme(dark);
            _txtManualConn.Foreground = (_txtManualConn.Text == PlaceholderManual)
                ? (Brush)_window.Resources["TextSecondary"]
                : (Brush)_window.Resources["TextPrimary"];
        }

        private static void WriteLog(string message)
        {
            _window.Dispatcher.Invoke(() =>
            {
                string ts = DateTime.Now.ToString("HH:mm:ss");
                _txtLog.AppendText("[" + ts + "] " + message + "\r\n");
                _txtLog.ScrollToEnd();
            });
        }

        private static void SetBusyState(bool busy)
        {
            _isBusy = busy;
            _btnRefresh.IsEnabled = !busy;
            _btnManualConn.IsEnabled = !busy;
            _btnPickApk.IsEnabled = !busy;
            _btnDetectPair.IsEnabled = !busy;
            _btnPairNow.IsEnabled = !busy;
        }

        private static AdbResult InvokeProcessSync(string fileName, string arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var proc = Process.Start(psi))
            {
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                return new AdbResult
                {
                    ExitCode = proc.ExitCode,
                    Output = (stdout + "\n" + stderr).Trim()
                };
            }
        }

        private static Process StartAdbAsync(string arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName = _adbExe,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            return Process.Start(psi);
        }

        private static DeviceInfo ParseFirstDevice(string devicesOutput)
        {
            if (string.IsNullOrEmpty(devicesOutput)) return null;
            foreach (string rawLine in devicesOutput.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                var m = Regex.Match(rawLine, @"^(\S+)\s+device(?:\s+(.*))?$");
                if (m.Success)
                {
                    string serial = m.Groups[1].Value;
                    string extra = m.Groups[2].Value;
                    var mm = Regex.Match(extra, @"model:(\S+)");
                    string label = mm.Success ? mm.Groups[1].Value.Replace('_', ' ') : serial;
                    return new DeviceInfo { Serial = serial, Label = label };
                }
            }
            return null;
        }

        private static void UpdateConnectionStatusAsync(Action onDone = null)
        {
            if (_isChecking) return;
            if (string.IsNullOrEmpty(_adbExe))
            {
                _statusDot.Fill = BrushFromHex("#FF453A");
                _statusTitle.Text = "ADB no encontrado";
                _statusSub.Text = "Instala Android Platform Tools en el sistema";
                return;
            }

            _isChecking = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var res = InvokeProcessSync(_adbExe, "devices -l");
                    var found = ParseFirstDevice(res.Output);

                    if (found == null)
                    {
                        var mdns = InvokeProcessSync(_adbExe, "mdns services");
                        foreach (string line in mdns.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            var m = Regex.Match(line, @"_adb-tls-connect\._tcp\s+(\d{1,3}(?:\.\d{1,3}){3}:\d+)");
                            if (m.Success)
                            {
                                string target = m.Groups[1].Value;
                                WriteLog("Teléfono detectado por mDNS en " + target + ". Conectando...");
                                InvokeProcessSync(_adbExe, "connect " + target);
                            }
                        }
                        res = InvokeProcessSync(_adbExe, "devices -l");
                        found = ParseFirstDevice(res.Output);
                    }

                    _window.Dispatcher.Invoke(() =>
                    {
                        if (found != null)
                        {
                            _connectedSerial = found.Serial;
                            _statusDot.Fill = BrushFromHex("#30D158");
                            _statusTitle.Text = "Conectado · " + found.Label;
                            _statusSub.Text = "Listo para recibir e instalar archivos .apk";
                        }
                        else
                        {
                            _connectedSerial = null;
                            _statusDot.Fill = BrushFromHex("#FF453A");
                            _statusTitle.Text = "Sin teléfono conectado";
                            _statusSub.Text = "Activa «Depuración inalámbrica» y pulsa «Buscar por Wi-Fi»";
                        }
                        if (onDone != null) onDone();
                    });
                }
                finally
                {
                    _isChecking = false;
                }
            });
        }

        private static void StartNextApkInQueue()
        {
            if (_apkQueue.Count == 0)
            {
                _pollTimer.Stop();
                _activePhase = "";
                SetBusyState(false);
                return;
            }

            string apkPath = _apkQueue.Dequeue();
            var fi = new FileInfo(apkPath);
            _activeApkName = fi.Name;
            _activeTotalBytes = Math.Max(1L, fi.Length);
            string sizeMb = (fi.Length / 1048576.0).ToString("0.0", EsCulture);

            _progressPanel.Visibility = Visibility.Visible;
            _installProgress.Foreground = (Brush)_window.Resources["AccentBrush"];
            _installProgress.Value = 2;
            _txtProgressPct.Visibility = Visibility.Visible;
            _txtProgressPct.Text = "2 %";
            Grid.SetColumnSpan(_txtProgressLabel, 1);
            _txtProgressLabel.HorizontalAlignment = HorizontalAlignment.Left;
            _txtProgressLabel.FontWeight = FontWeights.Normal;
            _txtProgressLabel.Foreground = (Brush)_window.Resources["TextPrimary"];
            _txtProgressLabel.Text = "Transfiriendo '" + fi.Name + "' (0,0 / " + sizeMb + " MB)...";
            WriteLog("Enviando '" + fi.Name + "' (" + sizeMb + " MB)...");

            InvokeProcessSync(_adbExe, "-s \"" + _connectedSerial + "\" shell rm -f " + RemoteTmpApk);

            _activePhase = "push";
            _activeStopwatch = Stopwatch.StartNew();
            _activeProcess = StartAdbAsync("-s \"" + _connectedSerial + "\" push \"" + apkPath + "\" " + RemoteTmpApk);

            if (!_pollTimer.IsEnabled) _pollTimer.Start();
        }

        private static void EnqueueApkFiles(string[] paths)
        {
            if (_isBusy || paths == null || paths.Length == 0) return;

            if (string.IsNullOrEmpty(_connectedSerial))
            {
                WriteLog("No hay ningún teléfono conectado. Activa «Depuración inalámbrica» y pulsa «Buscar por Wi-Fi».");
                MessageBox.Show(
                    "No se detectó ningún teléfono conectado.\n\nActiva «Depuración inalámbrica» en tu Android y pulsa «Buscar por Wi-Fi».",
                    "Teléfono no conectado",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            int added = 0;
            foreach (string p in paths)
            {
                if (File.Exists(p) && string.Equals(System.IO.Path.GetExtension(p), ".apk", StringComparison.OrdinalIgnoreCase))
                {
                    _apkQueue.Enqueue(p);
                    added++;
                }
                else
                {
                    WriteLog("Ignorado (no es un archivo .apk): " + p);
                }
            }

            if (added > 0)
            {
                SetBusyState(true);
                StartNextApkInQueue();
            }
        }

        private static void TryAutoDetectPairing(bool silent)
        {
            if (string.IsNullOrEmpty(_adbExe)) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var mdns = InvokeProcessSync(_adbExe, "mdns services");
                string foundPair = null;
                foreach (string line in mdns.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var m = Regex.Match(line, @"_adb-tls-pairing\._tcp\s+(\d{1,3}(?:\.\d{1,3}){3}:\d+)");
                    if (m.Success)
                    {
                        foundPair = m.Groups[1].Value;
                        break;
                    }
                }

                _window.Dispatcher.Invoke(() =>
                {
                    if (!string.IsNullOrEmpty(foundPair))
                    {
                        if (_txtPairEndpoint.Text != foundPair)
                        {
                            _txtPairEndpoint.Text = foundPair;
                            _txtPairResult.Foreground = BrushFromHex("#30D158");
                            _txtPairResult.Text = "¡Teléfono detectado en " + foundPair + "! Escribe el código de 6 dígitos y pulsa Enter.";
                            _txtPairCode.Focus();
                        }
                    }
                    else if (!silent)
                    {
                        _txtPairResult.Foreground = BrushFromHex("#FF453A");
                        _txtPairResult.Text = "No se detectó automáticamente. Abre «Vincular dispositivo con código de vinculación» en tu teléfono (en el mismo Wi-Fi) o escribe la IP:puerto manualmente.";
                    }
                });
            });
        }

        private static string GetCurrentWifiSsid()
        {
            try
            {
                var res = InvokeProcessSync("netsh", "wlan show interfaces");
                foreach (string line in res.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var m = Regex.Match(line, @"^\s*SSID\s*:\s*(.+)$");
                    if (m.Success) return m.Groups[1].Value.Trim();
                }
            }
            catch { }
            return null;
        }

        private static string[] PickApkFilesSafely()
        {
            try
            {
                var dialog = new OpenFileDialog
                {
                    Title = "Selecciona uno o varios archivos APK",
                    Filter = "Archivos APK (*.apk)|*.apk",
                    Multiselect = true,
                    CheckFileExists = true
                };
                if (dialog.ShowDialog(_window) == true)
                {
                    return dialog.FileNames;
                }
                return null;
            }
            catch (Exception ex)
            {
                WriteLog("El selector moderno del sistema falló (" + ex.Message + "). Usando selector clásico compatible...");
            }

            try
            {
                using (var modernFallback = new Forms.OpenFileDialog())
                {
                    modernFallback.Title = "Selecciona uno o varios archivos APK";
                    modernFallback.Filter = "Archivos APK (*.apk)|*.apk";
                    modernFallback.Multiselect = true;
                    modernFallback.CheckFileExists = true;
                    modernFallback.AutoUpgradeEnabled = true;
                    if (modernFallback.ShowDialog() == Forms.DialogResult.OK)
                    {
                        return modernFallback.FileNames;
                    }
                    return null;
                }
            }
            catch (Exception exModern)
            {
                WriteLog("Selector moderno alternativo falló (" + exModern.Message + "). Usando selector clásico compatible...");
            }

            try
            {
                using (var fallback = new Forms.OpenFileDialog())
                {
                    fallback.Title = "Selecciona uno o varios archivos APK";
                    fallback.Filter = "Archivos APK (*.apk)|*.apk";
                    fallback.Multiselect = true;
                    fallback.CheckFileExists = true;
                    fallback.AutoUpgradeEnabled = false;
                    if (fallback.ShowDialog() == Forms.DialogResult.OK)
                    {
                        return fallback.FileNames;
                    }
                }
            }
            catch (Exception ex2)
            {
                WriteLog("No se pudo abrir el selector de archivos: " + ex2.Message);
                MessageBox.Show(
                    "No se pudo abrir el selector de archivos del sistema.\n\nPuedes arrastrar y soltar el archivo .apk directamente sobre la ventana.",
                    "Selector no disponible",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            return null;
        }

        private static void SetupEvents(string[] initialApks)
        {
            _txtManualConn.Text = PlaceholderManual;
            _txtManualConn.Foreground = (Brush)_window.Resources["TextSecondary"];
            _txtManualConn.GotFocus += (s, e) =>
            {
                if (_txtManualConn.Text == PlaceholderManual)
                {
                    _txtManualConn.Text = "";
                    _txtManualConn.Foreground = (Brush)_window.Resources["TextPrimary"];
                }
            };
            _txtManualConn.LostFocus += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(_txtManualConn.Text))
                {
                    _txtManualConn.Text = PlaceholderManual;
                    _txtManualConn.Foreground = (Brush)_window.Resources["TextSecondary"];
                }
            };

            _btnTheme.Click += (s, e) => SetTheme(!_isDarkMode);

            _btnRefresh.Click += (s, e) =>
            {
                if (_isBusy) return;
                WriteLog("Buscando dispositivos por Wi-Fi...");
                UpdateConnectionStatusAsync();
            };

            _btnManualConn.Click += (s, e) =>
            {
                if (_isBusy) return;
                string ep = _txtManualConn.Text.Trim();
                if (string.IsNullOrWhiteSpace(ep) || ep == PlaceholderManual) return;
                WriteLog("Conectando manualmente a " + ep + "...");
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    var res = InvokeProcessSync(_adbExe, "connect " + ep);
                    WriteLog(res.Output);
                    UpdateConnectionStatusAsync();
                });
            };

            _btnPickApk.Click += (s, e) =>
            {
                if (_isBusy) return;
                string[] picked = PickApkFilesSafely();
                if (picked != null && picked.Length > 0)
                {
                    EnqueueApkFiles(picked);
                }
            };

            _dropZone.DragEnter += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effects = DragDropEffects.Copy;
                    _dropZone.Background = (Brush)_window.Resources["DropHoverBg"];
                    _dropZone.BorderBrush = (Brush)_window.Resources["AccentBrush"];
                }
                else
                {
                    e.Effects = DragDropEffects.None;
                }
            };

            _dropZone.DragLeave += (s, e) =>
            {
                _dropZone.Background = (Brush)_window.Resources["DropBg"];
                _dropZone.BorderBrush = (Brush)_window.Resources["DropBorder"];
            };

            _dropZone.Drop += (s, e) =>
            {
                _dropZone.Background = (Brush)_window.Resources["DropBg"];
                _dropZone.BorderBrush = (Brush)_window.Resources["DropBorder"];
                try
                {
                    if (e.Data.GetDataPresent(DataFormats.FileDrop))
                    {
                        string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                        if (files != null && files.Length > 0)
                        {
                            EnqueueApkFiles(files);
                        }
                    }
                }
                catch (Exception ex)
                {
                    WriteLog("Error al recibir archivos arrastrados: " + ex.Message);
                }
            };

            _btnDetectPair.Click += (s, e) => TryAutoDetectPairing(false);

            _btnPairNow.Click += (s, e) =>
            {
                if (string.IsNullOrEmpty(_adbExe)) return;
                string ep = _txtPairEndpoint.Text.Trim();
                string code = _txtPairCode.Text.Trim();
                if (string.IsNullOrWhiteSpace(ep) || string.IsNullOrWhiteSpace(code))
                {
                    _txtPairResult.Foreground = BrushFromHex("#FF453A");
                    _txtPairResult.Text = "Introduce tanto la IP:puerto como el código de 6 dígitos.";
                    return;
                }

                _txtPairResult.Foreground = (Brush)_window.Resources["TextSecondary"];
                _txtPairResult.Text = "Emparejando...";
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    var res = InvokeProcessSync(_adbExe, "pair " + ep + " " + code);
                    _window.Dispatcher.Invoke(() =>
                    {
                        if (res.ExitCode == 0 && res.Output.IndexOf("Successfully paired", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            _txtPairResult.Foreground = BrushFromHex("#30D158");
                            _txtPairResult.Text = "¡Emparejado correctamente! Conectando con el teléfono...";
                            _txtPairCode.Text = "";
                            UpdateConnectionStatusAsync();
                        }
                        else
                        {
                            _txtPairResult.Foreground = BrushFromHex("#FF453A");
                            _txtPairResult.Text = "Error al emparejar: " + res.Output;
                        }
                    });
                });
            };

            _txtManualConn.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) _btnManualConn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };

            _txtPairCode.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) _btnPairNow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };

            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _pollTimer.Tick += (s, e) =>
            {
                if (_activeProcess == null) return;

                if (_activePhase == "push")
                {
                    if (!_activeProcess.HasExited)
                    {
                        var stat = InvokeProcessSync(_adbExe, "-s \"" + _connectedSerial + "\" shell \"stat -c %s " + RemoteTmpApk + " 2>/dev/null\"");
                        long remoteBytes;
                        if (long.TryParse(stat.Output.Trim(), out remoteBytes) && _activeTotalBytes > 0)
                        {
                            double ratio = Math.Min(1.0, (double)remoteBytes / _activeTotalBytes);
                            int pct = (int)Math.Round(ratio * 85);
                            string sentMb = (remoteBytes / 1048576.0).ToString("0.0", EsCulture);
                            string totMb = (_activeTotalBytes / 1048576.0).ToString("0.0", EsCulture);
                            _installProgress.Value = pct;
                            _txtProgressPct.Text = pct + " %";
                            _txtProgressLabel.Text = "Transfiriendo '" + _activeApkName + "' (" + sentMb + " / " + totMb + " MB)...";
                        }
                    }
                    else
                    {
                        string stdout = _activeProcess.StandardOutput.ReadToEnd();
                        string stderr = _activeProcess.StandardError.ReadToEnd();
                        int code = _activeProcess.ExitCode;
                        _activeProcess.Dispose();
                        _activeProcess = null;

                        if (code != 0)
                        {
                            WriteLog("ERROR al transferir '" + _activeApkName + "': " + (stdout + "\n" + stderr).Trim());
                            _installProgress.Foreground = BrushFromHex("#FF453A");
                            _installProgress.Value = 0;
                            _txtProgressPct.Visibility = Visibility.Collapsed;
                            Grid.SetColumnSpan(_txtProgressLabel, 2);
                            _txtProgressLabel.HorizontalAlignment = HorizontalAlignment.Center;
                            _txtProgressLabel.FontWeight = FontWeights.SemiBold;
                            _txtProgressLabel.Foreground = BrushFromHex("#FF453A");
                            _txtProgressLabel.Text = "Error al transferir '" + _activeApkName + "'";
                            StartNextApkInQueue();
                            return;
                        }

                        _activePhase = "install";
                        _installProgress.Value = 90;
                        _txtProgressPct.Text = "90 %";
                        _txtProgressLabel.Text = "Instalando '" + _activeApkName + "' en Android...";
                        _activeProcess = StartAdbAsync("-s \"" + _connectedSerial + "\" shell pm install -r " + RemoteTmpApk);
                    }
                }
                else if (_activePhase == "install")
                {
                    if (_activeProcess.HasExited)
                    {
                        string stdout = _activeProcess.StandardOutput.ReadToEnd();
                        string stderr = _activeProcess.StandardError.ReadToEnd();
                        int code = _activeProcess.ExitCode;
                        _activeStopwatch.Stop();
                        string elapsed = _activeStopwatch.Elapsed.TotalSeconds.ToString("0.0", EsCulture);
                        string outStr = (stdout + "\n" + stderr).Trim();

                        _activeProcess.Dispose();
                        _activeProcess = null;

                        InvokeProcessSync(_adbExe, "-s \"" + _connectedSerial + "\" shell rm -f " + RemoteTmpApk);

                        if (code == 0 && outStr.IndexOf("Success", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            _installProgress.Value = 100;
                            _installProgress.Foreground = BrushFromHex("#30D158");
                            _txtProgressPct.Visibility = Visibility.Collapsed;
                            Grid.SetColumnSpan(_txtProgressLabel, 2);
                            _txtProgressLabel.HorizontalAlignment = HorizontalAlignment.Center;
                            _txtProgressLabel.FontWeight = FontWeights.SemiBold;
                            _txtProgressLabel.Foreground = BrushFromHex("#30D158");
                            _txtProgressLabel.Text = "✓ APK instalado exitosamente en " + elapsed + " s";
                            WriteLog("OK: '" + _activeApkName + "' instalado en " + elapsed + " s.");
                        }
                        else
                        {
                            _installProgress.Foreground = BrushFromHex("#FF453A");
                            _txtProgressPct.Visibility = Visibility.Collapsed;
                            Grid.SetColumnSpan(_txtProgressLabel, 2);
                            _txtProgressLabel.HorizontalAlignment = HorizontalAlignment.Center;
                            _txtProgressLabel.FontWeight = FontWeights.SemiBold;
                            _txtProgressLabel.Foreground = BrushFromHex("#FF453A");
                            _txtProgressLabel.Text = "Error al instalar '" + _activeApkName + "'";
                            WriteLog("ERROR al instalar '" + _activeApkName + "': " + outStr);
                            if (outStr.IndexOf("INSTALL_FAILED_UPDATE_INCOMPATIBLE", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                WriteLog("Pista: desinstala la versión anterior firmada con otra clave e inténtalo de nuevo.");
                            }
                        }

                        StartNextApkInQueue();
                    }
                }
            };

            _radarTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _radarTimer.Tick += (s, e) =>
            {
                if (_isBusy) return;
                if (_mainTabs.SelectedIndex == 1)
                {
                    TryAutoDetectPairing(true);
                }
                else if (string.IsNullOrEmpty(_connectedSerial))
                {
                    UpdateConnectionStatusAsync();
                }
            };

            _window.SourceInitialized += (s, e) =>
            {
                IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                WinNative.SetCloak(hwnd, true);
                WinNative.SetWindowClassBackground(hwnd, 0x00161414);
                WinNative.SetDarkTitleBar(hwnd, _isDarkMode);
            };

            _window.ContentRendered += (s, e) =>
            {
                IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                WinNative.SetCloak(hwnd, false);

                WriteLog("Aplicación iniciada.");
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    string ssid = GetCurrentWifiSsid();
                    if (!string.IsNullOrEmpty(ssid))
                    {
                        _window.Dispatcher.Invoke(() =>
                        {
                            _txtWifiInfo.Text = "Wi-Fi del PC: " + ssid + "  ·  Conecta tu teléfono a esta misma red";
                        });
                    }
                });

                UpdateConnectionStatusAsync(() =>
                {
                    if (initialApks != null && initialApks.Length > 0)
                    {
                        EnqueueApkFiles(initialApks);
                    }
                });
                _radarTimer.Start();
            };

            _window.Closed += (s, e) =>
            {
                if (_radarTimer != null) _radarTimer.Stop();
                if (_pollTimer != null) _pollTimer.Stop();
            };
        }

        private static string GetXaml()
        {
            return @"<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Title='ADB Wireless Transfer'
        Height='680' Width='560'
        MinHeight='650' MinWidth='500'
        WindowStartupLocation='CenterScreen'
        Background='{DynamicResource BgWindow}'
        FontFamily='Segoe UI'>
    <Window.Resources>
        <SolidColorBrush x:Key='BgWindow' Color='#141416'/>
        <SolidColorBrush x:Key='BgCard' Color='#1C1C1F'/>
        <SolidColorBrush x:Key='BgInput' Color='#151518'/>
        <SolidColorBrush x:Key='BgSubtle' Color='#26262A'/>
        <SolidColorBrush x:Key='BorderCol' Color='#2E2E33'/>
        <SolidColorBrush x:Key='TextPrimary' Color='#F5F5F7'/>
        <SolidColorBrush x:Key='TextSecondary' Color='#8E8E93'/>
        <SolidColorBrush x:Key='DropBg' Color='#18181B'/>
        <SolidColorBrush x:Key='DropHoverBg' Color='#1B2638'/>
        <SolidColorBrush x:Key='DropBorder' Color='#323238'/>
        <SolidColorBrush x:Key='AccentBrush' Color='#0A84FF'/>
        <SolidColorBrush x:Key='AccentHover' Color='#0070E0'/>
        <SolidColorBrush x:Key='ProgressBg' Color='#2A2A2F'/>
        <SolidColorBrush x:Key='ScrollThumb' Color='#3A3A40'/>
        <SolidColorBrush x:Key='ScrollThumbHover' Color='#52525A'/>

        <Style TargetType='ScrollBar'>
            <Setter Property='Width' Value='8'/>
            <Setter Property='MinWidth' Value='8'/>
            <Setter Property='Background' Value='Transparent'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='ScrollBar'>
                        <Grid Background='Transparent' Margin='2,4,2,4'>
                            <Track x:Name='PART_Track' IsDirectionReversed='True'>
                                <Track.Thumb>
                                    <Thumb>
                                        <Thumb.Template>
                                            <ControlTemplate TargetType='Thumb'>
                                                <Border x:Name='thumbBd' Background='{DynamicResource ScrollThumb}' CornerRadius='3'/>
                                                <ControlTemplate.Triggers>
                                                    <Trigger Property='IsMouseOver' Value='True'>
                                                        <Setter TargetName='thumbBd' Property='Background' Value='{DynamicResource ScrollThumbHover}'/>
                                                    </Trigger>
                                                </ControlTemplate.Triggers>
                                            </ControlTemplate>
                                        </Thumb.Template>
                                    </Thumb>
                                </Track.Thumb>
                            </Track>
                        </Grid>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key='PrimaryButton' TargetType='Button'>
            <Setter Property='Background' Value='{DynamicResource AccentBrush}'/>
            <Setter Property='Foreground' Value='White'/>
            <Setter Property='FontWeight' Value='SemiBold'/>
            <Setter Property='FontSize' Value='13'/>
            <Setter Property='Padding' Value='16,9'/>
            <Setter Property='BorderThickness' Value='0'/>
            <Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Button'>
                        <Border x:Name='border' Background='{TemplateBinding Background}' CornerRadius='9' Padding='{TemplateBinding Padding}'>
                            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsMouseOver' Value='True'>
                                <Setter TargetName='border' Property='Background' Value='{DynamicResource AccentHover}'/>
                            </Trigger>
                            <Trigger Property='IsEnabled' Value='False'>
                                <Setter TargetName='border' Property='Opacity' Value='0.45'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key='SecondaryButton' TargetType='Button'>
            <Setter Property='Background' Value='{DynamicResource BgSubtle}'/>
            <Setter Property='Foreground' Value='{DynamicResource TextPrimary}'/>
            <Setter Property='FontWeight' Value='SemiBold'/>
            <Setter Property='FontSize' Value='12.5'/>
            <Setter Property='Padding' Value='12,7'/>
            <Setter Property='BorderBrush' Value='{DynamicResource BorderCol}'/>
            <Setter Property='BorderThickness' Value='1'/>
            <Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Button'>
                        <Border x:Name='border' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8' Padding='{TemplateBinding Padding}'>
                            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsMouseOver' Value='True'>
                                <Setter TargetName='border' Property='Opacity' Value='0.82'/>
                            </Trigger>
                            <Trigger Property='IsEnabled' Value='False'>
                                <Setter TargetName='border' Property='Opacity' Value='0.4'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key='CleanTextBox' TargetType='TextBox'>
            <Setter Property='FontSize' Value='13'/>
            <Setter Property='Padding' Value='10,7'/>
            <Setter Property='Background' Value='{DynamicResource BgInput}'/>
            <Setter Property='Foreground' Value='{DynamicResource TextPrimary}'/>
            <Setter Property='CaretBrush' Value='{DynamicResource TextPrimary}'/>
            <Setter Property='BorderBrush' Value='{DynamicResource BorderCol}'/>
            <Setter Property='BorderThickness' Value='1'/>
            <Setter Property='VerticalContentAlignment' Value='Center'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='TextBox'>
                        <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8'>
                            <ScrollViewer x:Name='PART_ContentHost' Margin='2'/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsKeyboardFocused' Value='True'>
                                <Setter TargetName='bd' Property='BorderBrush' Value='{DynamicResource AccentBrush}'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key='PillProgressBar' TargetType='ProgressBar'>
            <Setter Property='Height' Value='8'/>
            <Setter Property='Minimum' Value='0'/>
            <Setter Property='Maximum' Value='100'/>
            <Setter Property='Foreground' Value='{DynamicResource AccentBrush}'/>
            <Setter Property='Background' Value='{DynamicResource ProgressBg}'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='ProgressBar'>
                        <Grid x:Name='TemplateRoot'>
                            <Border x:Name='PART_Track' Background='{TemplateBinding Background}' CornerRadius='4'/>
                            <Border x:Name='PART_Indicator' Background='{TemplateBinding Foreground}' CornerRadius='4' HorizontalAlignment='Left'/>
                        </Grid>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style TargetType='TabItem'>
            <Setter Property='Foreground' Value='{DynamicResource TextSecondary}'/>
            <Setter Property='Background' Value='Transparent'/>
            <Setter Property='Padding' Value='14,7'/>
            <Setter Property='FontSize' Value='12.5'/>
            <Setter Property='FontWeight' Value='SemiBold'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='TabItem'>
                        <Border x:Name='Bd' Background='{TemplateBinding Background}' CornerRadius='7' Padding='{TemplateBinding Padding}' Margin='0,0,6,0' Cursor='Hand'>
                            <ContentPresenter ContentSource='Header' HorizontalAlignment='Center' VerticalAlignment='Center'/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsSelected' Value='True'>
                                <Setter TargetName='Bd' Property='Background' Value='{DynamicResource BgSubtle}'/>
                                <Setter Property='Foreground' Value='{DynamicResource TextPrimary}'/>
                            </Trigger>
                            <Trigger Property='IsMouseOver' Value='True'>
                                <Setter Property='Foreground' Value='{DynamicResource TextPrimary}'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Window.Resources>

    <Grid Margin='20'>
        <Grid.RowDefinitions>
            <RowDefinition Height='Auto'/>
            <RowDefinition Height='Auto'/>
            <RowDefinition Height='*'/>
            <RowDefinition Height='Auto'/>
        </Grid.RowDefinitions>

        <Grid Grid.Row='0' Margin='0,0,0,14'>
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width='*'/>
                <ColumnDefinition Width='Auto'/>
            </Grid.ColumnDefinitions>
            <StackPanel Grid.Column='0' Margin='0,0,12,0'>
                <TextBlock Text='ADB Wireless Transfer' FontSize='20' FontWeight='SemiBold' Foreground='{DynamicResource TextPrimary}'/>
                <TextBlock x:Name='TxtWifiInfo' Text='Envía e instala aplicaciones en tu Android sin cables' FontSize='12' Foreground='{DynamicResource TextSecondary}' Margin='0,3,0,0' TextTrimming='CharacterEllipsis'/>
            </StackPanel>
            <Button x:Name='BtnTheme' Grid.Column='1' Content='Modo claro' Style='{StaticResource SecondaryButton}' VerticalAlignment='Center'/>
        </Grid>

        <Border Grid.Row='1' Background='{DynamicResource BgCard}' BorderBrush='{DynamicResource BorderCol}' BorderThickness='1' CornerRadius='12' Padding='14' Margin='0,0,0,14'>
            <Grid>
                <Grid.RowDefinitions>
                    <RowDefinition Height='Auto'/>
                    <RowDefinition Height='Auto'/>
                </Grid.RowDefinitions>

                <Grid Grid.Row='0'>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width='Auto'/>
                        <ColumnDefinition Width='*'/>
                        <ColumnDefinition Width='Auto'/>
                    </Grid.ColumnDefinitions>
                    <Ellipse x:Name='StatusDot' Grid.Column='0' Width='10' Height='10' Fill='#FF453A' VerticalAlignment='Center' Margin='2,0,10,0'/>
                    <StackPanel Grid.Column='1' VerticalAlignment='Center' Margin='0,0,12,0'>
                        <TextBlock x:Name='StatusTitle' Text='Buscando teléfono...' FontSize='13.5' FontWeight='SemiBold' Foreground='{DynamicResource TextPrimary}' TextTrimming='CharacterEllipsis'/>
                        <TextBlock x:Name='StatusSub' Text='Activa «Depuración inalámbrica» en tu Android' FontSize='11.5' Foreground='{DynamicResource TextSecondary}' TextTrimming='CharacterEllipsis' Margin='0,1,0,0'/>
                    </StackPanel>
                    <Button x:Name='BtnRefresh' Grid.Column='2' Content='Buscar por Wi-Fi' Style='{StaticResource SecondaryButton}' VerticalAlignment='Center'/>
                </Grid>

                <Grid Grid.Row='1' Margin='0,12,0,0'>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width='*'/>
                        <ColumnDefinition Width='Auto'/>
                    </Grid.ColumnDefinitions>
                    <TextBox x:Name='TxtManualConnect' Grid.Column='0' Style='{StaticResource CleanTextBox}' ToolTip='Opcional: escribe IP:puerto si el radar automático no lo detecta' Margin='0,0,8,0'/>
                    <Button x:Name='BtnManualConnect' Grid.Column='1' Content='Conectar IP' Style='{StaticResource SecondaryButton}'/>
                </Grid>
            </Grid>
        </Border>

        <TabControl x:Name='MainTabs' Grid.Row='2' Background='Transparent' BorderThickness='0'>
            <TabItem Header='Instalar APK'>
                <Border Background='{DynamicResource BgCard}' BorderBrush='{DynamicResource BorderCol}' BorderThickness='1' CornerRadius='12' Padding='16' Margin='0,10,0,0'>
                    <Grid>
                        <Grid.RowDefinitions>
                            <RowDefinition Height='*'/>
                            <RowDefinition Height='Auto'/>
                            <RowDefinition Height='Auto'/>
                        </Grid.RowDefinitions>

                        <Border x:Name='DropZone' Grid.Row='0' MinHeight='128' Background='{DynamicResource DropBg}' BorderBrush='{DynamicResource DropBorder}' BorderThickness='1.5' CornerRadius='10' AllowDrop='True' Padding='16,12'>
                            <StackPanel VerticalAlignment='Center' HorizontalAlignment='Center'>
                                <TextBlock Text='Arrastra aquí tus archivos .apk' FontSize='15.5' FontWeight='SemiBold' Foreground='{DynamicResource TextPrimary}' HorizontalAlignment='Center'/>
                                <TextBlock Text='Se transferirán e instalarán automáticamente en tu teléfono' FontSize='12' Foreground='{DynamicResource TextSecondary}' HorizontalAlignment='Center' Margin='0,4,0,12'/>
                                <Button x:Name='BtnPickApk' Content='Seleccionar archivo APK...' Style='{StaticResource PrimaryButton}' HorizontalAlignment='Center'/>
                            </StackPanel>
                        </Border>

                        <StackPanel x:Name='ProgressPanel' Grid.Row='1' Margin='0,12,0,0' Visibility='Collapsed'>
                            <Grid Margin='0,0,0,6'>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width='*'/>
                                    <ColumnDefinition Width='Auto'/>
                                </Grid.ColumnDefinitions>
                                <TextBlock x:Name='TxtProgressLabel' Grid.Column='0' Text='Preparando...' FontSize='12' Foreground='{DynamicResource TextPrimary}' TextTrimming='CharacterEllipsis'/>
                                <TextBlock x:Name='TxtProgressPct' Grid.Column='1' Text='0 %' FontSize='12' FontWeight='SemiBold' Foreground='{DynamicResource AccentBrush}' Margin='8,0,0,0'/>
                            </Grid>
                            <ProgressBar x:Name='InstallProgress' Style='{StaticResource PillProgressBar}' Value='0'/>
                        </StackPanel>

                        <Border Grid.Row='2' Background='{DynamicResource BgInput}' BorderBrush='{DynamicResource BorderCol}' BorderThickness='1' CornerRadius='8' Margin='0,12,0,0' Padding='4'>
                            <TextBox x:Name='TxtLog' Height='88' IsReadOnly='True' VerticalScrollBarVisibility='Auto' TextWrapping='Wrap' FontFamily='Consolas' FontSize='11.5' Background='Transparent' Foreground='{DynamicResource TextSecondary}' BorderThickness='0' Padding='6'/>
                        </Border>
                    </Grid>
                </Border>
            </TabItem>

            <TabItem Header='Emparejar (primera vez)'>
                <Border Background='{DynamicResource BgCard}' BorderBrush='{DynamicResource BorderCol}' BorderThickness='1' CornerRadius='12' Padding='16' Margin='0,10,0,0'>
                    <StackPanel>
                        <TextBlock Text='Solo necesitas hacer esto una vez por teléfono:' FontSize='13.5' FontWeight='SemiBold' Foreground='{DynamicResource TextPrimary}' Margin='0,0,0,8'/>
                        <Border Background='{DynamicResource BgInput}' BorderBrush='{DynamicResource BorderCol}' BorderThickness='1' CornerRadius='9' Padding='12' Margin='0,0,0,14'>
                            <StackPanel>
                                <TextBlock Text='1. En Android ve a Ajustes → Opciones de desarrollador → Depuración inalámbrica.' FontSize='12.5' Foreground='{DynamicResource TextPrimary}' TextWrapping='Wrap'/>
                                <TextBlock Text='2. Actívala y toca en «Vincular dispositivo con código de vinculación».' FontSize='12.5' Foreground='{DynamicResource TextPrimary}' TextWrapping='Wrap' Margin='0,5,0,0'/>
                                <TextBlock Text='3. La IP:puerto se detectará sola; escribe el código de 6 dígitos y pulsa Enter.' FontSize='12.5' Foreground='{DynamicResource TextPrimary}' TextWrapping='Wrap' Margin='0,5,0,0'/>
                            </StackPanel>
                        </Border>

                        <TextBlock Text='IP y puerto de vinculación' FontSize='12' FontWeight='SemiBold' Foreground='{DynamicResource TextSecondary}' Margin='0,0,0,4'/>
                        <Grid Margin='0,0,0,10'>
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width='*'/>
                                <ColumnDefinition Width='Auto'/>
                            </Grid.ColumnDefinitions>
                            <TextBox x:Name='TxtPairEndpoint' Grid.Column='0' Style='{StaticResource CleanTextBox}' Margin='0,0,8,0'/>
                            <Button x:Name='BtnDetectPair' Grid.Column='1' Content='Detectar' Style='{StaticResource SecondaryButton}'/>
                        </Grid>

                        <TextBlock Text='Código de vinculación (6 dígitos)' FontSize='12' FontWeight='SemiBold' Foreground='{DynamicResource TextSecondary}' Margin='0,0,0,4'/>
                        <TextBox x:Name='TxtPairCode' Style='{StaticResource CleanTextBox}' Margin='0,0,0,14'/>

                        <Button x:Name='BtnPairNow' Content='Vincular teléfono ahora' Style='{StaticResource PrimaryButton}' HorizontalAlignment='Left'/>

                        <TextBlock x:Name='TxtPairResult' Text='' FontSize='12.5' TextWrapping='Wrap' Margin='0,12,0,0'/>
                    </StackPanel>
                </Border>
            </TabItem>
        </TabControl>

        <TextBlock Grid.Row='3' Text='Consejo: asegúrate de que tu teléfono y tu PC estén en la misma banda Wi-Fi.' FontSize='11.5' Foreground='{DynamicResource TextSecondary}' Margin='2,10,0,0'/>
    </Grid>
</Window>";
        }
    }
}
