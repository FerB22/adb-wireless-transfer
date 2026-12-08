using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace CompiladorAPK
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

    public class Program
    {
        private static readonly CultureInfo EsCulture = CultureInfo.GetCultureInfo("es-ES");

        private static bool _isDarkMode = true;
        private static bool _isBuilding = false;
        private static volatile bool _cancelRequested = false;
        private static Process _activeProcess;

        private static string _lastApkPath = "";
        private static int _expectedTasks = 42;
        private static double _expectedSeconds = 22.0;
        private static int _seenTasks = 0;
        private static Stopwatch _buildSw;
        private static DispatcherTimer _uiTimer;

        private static Window _window;
        private static Button _btnTheme;
        private static TextBox _txtOrig;
        private static Button _btnPickOrig;
        private static TextBox _txtAux;
        private static Button _btnPickAux;
        private static RadioButton _rbRelease;
        private static RadioButton _rbDebug;
        private static Button _btnBuild;
        private static Button _btnCancel;
        private static Ellipse _statusDot;
        private static TextBlock _txtStage;
        private static TextBlock _txtPct;
        private static TextBlock _txtEta;
        private static ProgressBar _progressBar;
        private static Border _resultCard;
        private static TextBlock _txtResultMeta;
        private static TextBox _txtOutputPath;
        private static Button _btnOpenFolder;
        private static Button _btnCopyPath;
        private static Button _btnSendWifi;
        private static TextBox _txtLog;

        [STAThread]
        public static void Main(string[] args)
        {
            LoadStats();

            var app = new Application();
            _window = (Window)XamlReader.Parse(GetXaml());

            string iconPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "compilador_icon.ico");
            if (File.Exists(iconPath))
            {
                _window.Icon = BitmapFrame.Create(new Uri(iconPath, UriKind.Absolute));
            }

            BindControls();
            SetupEvents();

            app.Run(_window);
        }

        private static string ConfigFilePath()
        {
            return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.txt");
        }

        private static void LoadConfig()
        {
            try
            {
                string path = ConfigFilePath();
                if (!File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                if (lines.Length >= 1 && !string.IsNullOrWhiteSpace(lines[0])) _txtOrig.Text = lines[0].Trim();
                if (lines.Length >= 2 && !string.IsNullOrWhiteSpace(lines[1])) _txtAux.Text = lines[1].Trim();
            }
            catch { }
        }

        private static void SaveConfig(string orig, string aux)
        {
            try
            {
                File.WriteAllLines(ConfigFilePath(), new[] { orig ?? "", aux ?? "" }, Encoding.UTF8);
            }
            catch { }
        }

        private static string StatsFilePath()
        {
            return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "last_build_stats.txt");
        }

        private static void LoadStats()
        {
            try
            {
                string path = StatsFilePath();
                if (!File.Exists(path)) return;
                string[] parts = File.ReadAllText(path).Trim().Split('|');
                int t;
                double s;
                if (parts.Length >= 2 && int.TryParse(parts[0], out t) && t >= 5) _expectedTasks = t;
                if (parts.Length >= 2 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out s) && s >= 2.0) _expectedSeconds = s;
            }
            catch { }
        }

        private static void SaveStats(int tasks, double seconds)
        {
            try
            {
                if (tasks < 5) tasks = _expectedTasks;
                File.WriteAllText(StatsFilePath(), tasks.ToString() + "|" + seconds.ToString("0.0", CultureInfo.InvariantCulture));
                _expectedTasks = tasks;
                _expectedSeconds = seconds;
            }
            catch { }
        }

        private static void BindControls()
        {
            _btnTheme = (Button)_window.FindName("BtnTheme");
            _txtOrig = (TextBox)_window.FindName("TxtOrig");
            _btnPickOrig = (Button)_window.FindName("BtnPickOrig");
            _txtAux = (TextBox)_window.FindName("TxtAux");
            _btnPickAux = (Button)_window.FindName("BtnPickAux");
            _rbRelease = (RadioButton)_window.FindName("RbRelease");
            _rbDebug = (RadioButton)_window.FindName("RbDebug");
            _btnBuild = (Button)_window.FindName("BtnBuild");
            _btnCancel = (Button)_window.FindName("BtnCancel");
            _statusDot = (Ellipse)_window.FindName("StatusDot");
            _txtStage = (TextBlock)_window.FindName("TxtStage");
            _txtPct = (TextBlock)_window.FindName("TxtPct");
            _txtEta = (TextBlock)_window.FindName("TxtEta");
            _progressBar = (ProgressBar)_window.FindName("BuildProgress");
            _resultCard = (Border)_window.FindName("ResultCard");
            _txtResultMeta = (TextBlock)_window.FindName("TxtResultMeta");
            _txtOutputPath = (TextBox)_window.FindName("TxtOutputPath");
            _btnOpenFolder = (Button)_window.FindName("BtnOpenFolder");
            _btnCopyPath = (Button)_window.FindName("BtnCopyPath");
            _btnSendWifi = (Button)_window.FindName("BtnSendWifi");
            _txtLog = (TextBox)_window.FindName("TxtLog");

            LoadConfig();
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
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
                _window.Resources["AccentBrush"] = BrushFromHex("#007AFF");
                _window.Resources["AccentHover"] = BrushFromHex("#0062CC");
                _window.Resources["ProgressBg"] = BrushFromHex("#E5E5EA");
                _window.Resources["ScrollThumb"] = BrushFromHex("#C7C7CC");
                _window.Resources["ScrollThumbHover"] = BrushFromHex("#AEAEB2");
                _btnTheme.Content = "Modo oscuro";
            }

            try
            {
                IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                WinNative.SetDarkTitleBar(hwnd, dark);
            }
            catch { }
        }

        private static void AppendLog(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            _window.Dispatcher.BeginInvoke(new Action(() =>
            {
                string ts = DateTime.Now.ToString("HH:mm:ss");
                _txtLog.AppendText("[" + ts + "] " + text.TrimEnd() + "\r\n");
                _txtLog.ScrollToEnd();
            }));
        }

        private static void SetProgressUi(double pct, string stage, string dotHex)
        {
            _window.Dispatcher.BeginInvoke(new Action(() =>
            {
                double clamped = Math.Max(0, Math.Min(100, pct));
                _progressBar.Value = clamped;
                _txtPct.Text = ((int)Math.Round(clamped)) + " %";
                if (!string.IsNullOrEmpty(stage)) _txtStage.Text = stage;
                if (!string.IsNullOrEmpty(dotHex)) _statusDot.Fill = BrushFromHex(dotHex);
            }));
        }

        private static void SetBuildingState(bool building)
        {
            _isBuilding = building;
            _btnBuild.IsEnabled = !building;
            _btnCancel.Visibility = building ? Visibility.Visible : Visibility.Collapsed;
            _txtOrig.IsEnabled = !building;
            _btnPickOrig.IsEnabled = !building;
            _txtAux.IsEnabled = !building;
            _btnPickAux.IsEnabled = !building;
            _rbRelease.IsEnabled = !building;
            _rbDebug.IsEnabled = !building;
        }

        private static string PickFolder(string currentPath, string description)
        {
            using (var dlg = new Forms.FolderBrowserDialog())
            {
                dlg.Description = description;
                if (Directory.Exists(currentPath)) dlg.SelectedPath = currentPath;
                if (dlg.ShowDialog() == Forms.DialogResult.OK) return dlg.SelectedPath;
            }
            return null;
        }

        private static void StartBuild()
        {
            string orig = _txtOrig.Text.Trim().Trim('"');
            string aux = _txtAux.Text.Trim().Trim('"');
            bool isRelease = _rbRelease.IsChecked == true;
            string variantName = isRelease ? "release" : "debug";
            string gradleTask = isRelease ? "assembleRelease" : "assembleDebug";
            string apkFileName = isRelease ? "app-release.apk" : "app-debug.apk";

            if (string.IsNullOrWhiteSpace(orig) || !Directory.Exists(orig))
            {
                MessageBox.Show("Selecciona primero la carpeta raíz de tu proyecto Android.", "Ruta requerida", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool useAux = !string.IsNullOrWhiteSpace(aux) && !string.Equals(
                System.IO.Path.GetFullPath(orig).TrimEnd('\\'),
                System.IO.Path.GetFullPath(aux).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);

            string buildDir = useAux ? aux : orig;

            if (useAux && !Directory.Exists(System.IO.Path.Combine(orig, @"app\src")))
            {
                MessageBox.Show("No se encontró 'app\\src' dentro del proyecto origen:\n" + orig, "Ruta no válida", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!File.Exists(System.IO.Path.Combine(buildDir, "gradlew.bat")))
            {
                MessageBox.Show("No se encontró 'gradlew.bat' en:\n" + buildDir, "Carpeta de compilación no válida", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SaveConfig(orig, aux);

            _cancelRequested = false;
            _seenTasks = 0;
            _lastApkPath = "";
            _resultCard.Visibility = Visibility.Collapsed;
            _txtLog.Clear();
            SetBuildingState(true);

            _buildSw = Stopwatch.StartNew();
            _uiTimer.Start();
            SetProgressUi(3, useAux ? "Sincronizando código fuente con robocopy..." : "Preparando compilación en Gradle...", "#0A84FF");
            AppendLog("Iniciando compilación (" + gradleTask + ")...");

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    // Paso 1 (opcional): Robocopy diferencial de app\src cuando se usa carpeta auxiliar
                    if (useAux)
                    {
                        string srcFrom = System.IO.Path.Combine(orig, @"app\src");
                        string srcTo = System.IO.Path.Combine(aux, @"app\src");
                        int rcExit = RunProcessSync("robocopy", "\"" + srcFrom + "\" \"" + srcTo + "\" /MIR /NFL /NDL /NJH /NJS", aux, false);
                        if (_cancelRequested) { FinishCancelled(); return; }
                        if (rcExit >= 8)
                        {
                            FinishError("Robocopy falló con código " + rcExit + ".");
                            return;
                        }
                        AppendLog("Código fuente sincronizado correctamente.");
                    }
                    SetProgressUi(10, "Ejecutando Gradle (" + gradleTask + ")...", "#0A84FF");

                    // Paso 2: Gradle assembleRelease / assembleDebug
                    string gradlew = System.IO.Path.Combine(buildDir, "gradlew.bat");
                    int gradleExit = RunProcessSync("cmd.exe", "/c \"\"" + gradlew + "\" " + gradleTask + "\"", buildDir, true);
                    if (_cancelRequested) { FinishCancelled(); return; }
                    if (gradleExit != 0)
                    {
                        FinishError("Gradle terminó con errores (código " + gradleExit + "). Revisa el registro.");
                        return;
                    }

                    // Paso 3: Localizar (y copiar si se usó carpeta auxiliar) el APK resultante
                    string builtApk = System.IO.Path.Combine(buildDir, @"app\build\outputs\apk\" + variantName + @"\" + apkFileName);
                    if (!File.Exists(builtApk))
                    {
                        FinishError("La compilación terminó, pero no se encontró el APK en:\n" + builtApk);
                        return;
                    }

                    string destApk = builtApk;
                    if (useAux)
                    {
                        SetProgressUi(95, "Copiando APK al proyecto origen...", "#0A84FF");
                        string destDir = System.IO.Path.Combine(orig, @"app\build\outputs\apk\" + variantName);
                        Directory.CreateDirectory(destDir);
                        destApk = System.IO.Path.Combine(destDir, apkFileName);
                        File.Copy(builtApk, destApk, true);
                    }

                    _buildSw.Stop();
                    double totalSec = _buildSw.Elapsed.TotalSeconds;
                    SaveStats(_seenTasks, totalSec);

                    var fi = new FileInfo(destApk);
                    string sizeMb = (fi.Length / 1048576.0).ToString("0.0", EsCulture);
                    string secStr = totalSec.ToString("0.0", EsCulture);

                    _window.Dispatcher.Invoke(() =>
                    {
                        _uiTimer.Stop();
                        _lastApkPath = destApk;
                        _progressBar.Value = 100;
                        _txtPct.Text = "100 %";
                        _txtStage.Text = "Compilación completada en " + secStr + " s";
                        _txtEta.Text = "Listo · " + sizeMb + " MB";
                        _statusDot.Fill = BrushFromHex("#30D158");

                        _txtResultMeta.Text = apkFileName + "  ·  " + sizeMb + " MB  ·  " + secStr + " s";
                        _txtOutputPath.Text = destApk;
                        _resultCard.Visibility = Visibility.Visible;

                        string wifiExe = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\InstaladorAPKWiFi.exe"));
                        _btnSendWifi.Visibility = File.Exists(wifiExe) ? Visibility.Visible : Visibility.Collapsed;

                        AppendLog("APK listo en: " + destApk);
                        SetBuildingState(false);
                    });
                }
                catch (Exception ex)
                {
                    FinishError("Error inesperado: " + ex.Message);
                }
            });
        }

        private static int RunProcessSync(string fileName, string arguments, string workDir, bool trackGradleTasks)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using (var proc = new Process { StartInfo = psi })
            {
                _activeProcess = proc;
                proc.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    if (trackGradleTasks) HandleGradleLine(e.Data);
                };
                proc.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    AppendLog("[ERR] " + e.Data);
                };

                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                proc.WaitForExit();
                _activeProcess = null;
                return proc.ExitCode;
            }
        }

        private static void HandleGradleLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            AppendLog(line);

            var m = Regex.Match(line, @"^>\s*Task\s+(\S+)");
            if (m.Success)
            {
                _seenTasks++;
                string taskName = m.Groups[1].Value;
                double taskRatio = Math.Min(1.0, (double)_seenTasks / Math.Max(10, _expectedTasks));
                double pct = 10.0 + (taskRatio * 82.0);
                SetProgressUi(pct, "Tarea: " + taskName, "#0A84FF");
            }
            else if (line.IndexOf("BUILD SUCCESSFUL", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                SetProgressUi(94, "Compilación exitosa. Copiando APK...", "#30D158");
            }
        }

        private static void FinishError(string msg)
        {
            _window.Dispatcher.Invoke(() =>
            {
                _uiTimer.Stop();
                if (_buildSw != null) _buildSw.Stop();
                _statusDot.Fill = BrushFromHex("#FF453A");
                _txtStage.Text = "Error en la compilación";
                _txtEta.Text = "Revisa el registro inferior";
                AppendLog("ERROR: " + msg);
                SetBuildingState(false);
            });
        }

        private static void FinishCancelled()
        {
            _window.Dispatcher.Invoke(() =>
            {
                _uiTimer.Stop();
                if (_buildSw != null) _buildSw.Stop();
                _statusDot.Fill = BrushFromHex("#FF9F0A");
                _txtStage.Text = "Compilación cancelada";
                _txtEta.Text = "";
                AppendLog("Compilación cancelada por el usuario.");
                SetBuildingState(false);
            });
        }

        private static void SetupEvents()
        {
            _btnTheme.Click += (s, e) => SetTheme(!_isDarkMode);

            _btnPickOrig.Click += (s, e) =>
            {
                string picked = PickFolder(_txtOrig.Text, "Selecciona la carpeta raíz del proyecto Android origen");
                if (!string.IsNullOrEmpty(picked)) _txtOrig.Text = picked;
            };

            _btnPickAux.Click += (s, e) =>
            {
                string picked = PickFolder(_txtAux.Text, "Selecciona la carpeta auxiliar de compilación (sin tildes)");
                if (!string.IsNullOrEmpty(picked)) _txtAux.Text = picked;
            };

            _btnBuild.Click += (s, e) =>
            {
                if (!_isBuilding) StartBuild();
            };

            _btnCancel.Click += (s, e) =>
            {
                _cancelRequested = true;
                try
                {
                    var p = _activeProcess;
                    if (p != null && !p.HasExited)
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "taskkill",
                            Arguments = "/T /F /PID " + p.Id,
                            CreateNoWindow = true,
                            UseShellExecute = false
                        });
                    }
                }
                catch { }
            };

            _btnOpenFolder.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_lastApkPath) && File.Exists(_lastApkPath))
                {
                    Process.Start("explorer.exe", "/select,\"" + _lastApkPath + "\"");
                }
            };

            _btnCopyPath.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_lastApkPath))
                {
                    Clipboard.SetText(_lastApkPath);
                    AppendLog("Ruta copiada al portapapeles.");
                }
            };

            _btnSendWifi.Click += (s, e) =>
            {
                string wifiExe = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\InstaladorAPKWiFi.exe"));
                if (File.Exists(wifiExe) && File.Exists(_lastApkPath))
                {
                    Process.Start(wifiExe, "\"" + _lastApkPath + "\"");
                }
            };

            _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _uiTimer.Tick += (s, e) =>
            {
                if (!_isBuilding || _buildSw == null) return;
                double elapsed = _buildSw.Elapsed.TotalSeconds;
                double remaining = Math.Max(0, _expectedSeconds - elapsed);
                string elapsedStr = ((int)elapsed) + " s";
                string remStr = remaining > 1.0 ? "Faltan ~" + ((int)Math.Ceiling(remaining)) + " s" : "Finalizando...";
                _txtEta.Text = "Transcurrido: " + elapsedStr + "  ·  " + remStr;

                // Avance suave basado en tiempo si Gradle está en una tarea larga
                double timePct = 10.0 + Math.Min(1.0, elapsed / Math.Max(4.0, _expectedSeconds)) * 80.0;
                if (timePct > _progressBar.Value && _progressBar.Value < 92.0)
                {
                    _progressBar.Value = Math.Min(92.0, timePct);
                    _txtPct.Text = ((int)Math.Round(_progressBar.Value)) + " %";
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
                AppendLog("Listo para compilar. Las cachés incrementales de Gradle se conservan intactas.");
            };
        }

        private static string GetXaml()
        {
            return @"<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Title='Compilador APK'
        Height='680' Width='610'
        MinHeight='620' MinWidth='540'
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
            <Setter Property='FontSize' Value='12.5'/>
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
    </Window.Resources>

    <Grid Margin='20'>
        <Grid.RowDefinitions>
            <RowDefinition Height='Auto'/>
            <RowDefinition Height='Auto'/>
            <RowDefinition Height='Auto'/>
            <RowDefinition Height='Auto'/>
            <RowDefinition Height='*'/>
        </Grid.RowDefinitions>

        <!-- Cabecera -->
        <Grid Grid.Row='0' Margin='0,0,0,14'>
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width='*'/>
                <ColumnDefinition Width='Auto'/>
            </Grid.ColumnDefinitions>
            <StackPanel Grid.Column='0' Margin='0,0,12,0'>
                <TextBlock Text='Compilador APK' FontSize='20' FontWeight='SemiBold' Foreground='{DynamicResource TextPrimary}'/>
                <TextBlock Text='Sincronización incremental con robocopy + compilación Gradle' FontSize='12' Foreground='{DynamicResource TextSecondary}' Margin='0,3,0,0'/>
            </StackPanel>
            <Button x:Name='BtnTheme' Grid.Column='1' Content='Modo claro' Style='{StaticResource SecondaryButton}' VerticalAlignment='Center'/>
        </Grid>

        <!-- Tarjeta de rutas -->
        <Border Grid.Row='1' Background='{DynamicResource BgCard}' BorderBrush='{DynamicResource BorderCol}' BorderThickness='1' CornerRadius='12' Padding='14' Margin='0,0,0,14'>
            <StackPanel>
                <TextBlock Text='Proyecto origen (carpeta con tu código)' FontSize='11.5' FontWeight='SemiBold' Foreground='{DynamicResource TextSecondary}' Margin='0,0,0,4'/>
                <Grid Margin='0,0,0,10'>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width='*'/>
                        <ColumnDefinition Width='Auto'/>
                    </Grid.ColumnDefinitions>
                    <TextBox x:Name='TxtOrig' Grid.Column='0' Style='{StaticResource CleanTextBox}' Margin='0,0,8,0'/>
                    <Button x:Name='BtnPickOrig' Grid.Column='1' Content='Cambiar...' Style='{StaticResource SecondaryButton}'/>
                </Grid>

                <TextBlock Text='Carpeta auxiliar de compilación (opcional, sin tildes ni espacios)' FontSize='11.5' FontWeight='SemiBold' Foreground='{DynamicResource TextSecondary}' Margin='0,0,0,4'/>
                <Grid Margin='0,0,0,12'>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width='*'/>
                        <ColumnDefinition Width='Auto'/>
                    </Grid.ColumnDefinitions>
                    <TextBox x:Name='TxtAux' Grid.Column='0' Style='{StaticResource CleanTextBox}' Margin='0,0,8,0'/>
                    <Button x:Name='BtnPickAux' Grid.Column='1' Content='Cambiar...' Style='{StaticResource SecondaryButton}'/>
                </Grid>

                <Grid>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width='Auto'/>
                        <ColumnDefinition Width='*'/>
                        <ColumnDefinition Width='Auto'/>
                    </Grid.ColumnDefinitions>

                    <StackPanel Grid.Column='0' Orientation='Horizontal' VerticalAlignment='Center'>
                        <RadioButton x:Name='RbRelease' Content='Release' IsChecked='True' Foreground='{DynamicResource TextPrimary}' FontSize='12.5' Margin='0,0,14,0' VerticalContentAlignment='Center'/>
                        <RadioButton x:Name='RbDebug' Content='Debug' Foreground='{DynamicResource TextPrimary}' FontSize='12.5' VerticalContentAlignment='Center'/>
                    </StackPanel>

                    <StackPanel Grid.Column='2' Orientation='Horizontal'>
                        <Button x:Name='BtnCancel' Content='Cancelar' Style='{StaticResource SecondaryButton}' Margin='0,0,8,0' Visibility='Collapsed'/>
                        <Button x:Name='BtnBuild' Content='Compilar APK' Style='{StaticResource PrimaryButton}'/>
                    </StackPanel>
                </Grid>
            </StackPanel>
        </Border>

        <!-- Tarjeta de progreso -->
        <Border Grid.Row='2' Background='{DynamicResource BgCard}' BorderBrush='{DynamicResource BorderCol}' BorderThickness='1' CornerRadius='12' Padding='14' Margin='0,0,0,14'>
            <StackPanel>
                <Grid Margin='0,0,0,6'>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width='Auto'/>
                        <ColumnDefinition Width='*'/>
                        <ColumnDefinition Width='Auto'/>
                    </Grid.ColumnDefinitions>
                    <Ellipse x:Name='StatusDot' Grid.Column='0' Width='10' Height='10' Fill='#8E8E93' VerticalAlignment='Center' Margin='0,0,9,0'/>
                    <TextBlock x:Name='TxtStage' Grid.Column='1' Text='En espera' FontSize='13' FontWeight='SemiBold' Foreground='{DynamicResource TextPrimary}' TextTrimming='CharacterEllipsis' Margin='0,0,10,0'/>
                    <TextBlock x:Name='TxtPct' Grid.Column='2' Text='0 %' FontSize='12.5' FontWeight='SemiBold' Foreground='{DynamicResource AccentBrush}'/>
                </Grid>
                <ProgressBar x:Name='BuildProgress' Style='{StaticResource PillProgressBar}' Value='0'/>
                <TextBlock x:Name='TxtEta' Text='Pulsa «Compilar APK» para comenzar' FontSize='11.5' Foreground='{DynamicResource TextSecondary}' Margin='0,6,0,0'/>
            </StackPanel>
        </Border>

        <!-- Tarjeta de resultado (aparece al terminar) -->
        <Border x:Name='ResultCard' Grid.Row='3' Background='{DynamicResource BgCard}' BorderBrush='#30D158' BorderThickness='1' CornerRadius='12' Padding='14' Margin='0,0,0,14' Visibility='Collapsed'>
            <StackPanel>
                <TextBlock x:Name='TxtResultMeta' Text='app-release.apk' FontSize='13' FontWeight='SemiBold' Foreground='#30D158' Margin='0,0,0,6'/>
                <TextBox x:Name='TxtOutputPath' IsReadOnly='True' Style='{StaticResource CleanTextBox}' FontFamily='Consolas' FontSize='11.5' Margin='0,0,0,10'/>
                <StackPanel Orientation='Horizontal'>
                    <Button x:Name='BtnOpenFolder' Content='Abrir carpeta del APK' Style='{StaticResource SecondaryButton}' Margin='0,0,8,0'/>
                    <Button x:Name='BtnCopyPath' Content='Copiar ruta' Style='{StaticResource SecondaryButton}' Margin='0,0,8,0'/>
                    <Button x:Name='BtnSendWifi' Content='Enviar a Instalador Wi-Fi' Style='{StaticResource PrimaryButton}'/>
                </StackPanel>
            </StackPanel>
        </Border>

        <!-- Registro de Gradle en vivo -->
        <Border Grid.Row='4' Background='{DynamicResource BgInput}' BorderBrush='{DynamicResource BorderCol}' BorderThickness='1' CornerRadius='10' Padding='4'>
            <TextBox x:Name='TxtLog' IsReadOnly='True' VerticalScrollBarVisibility='Auto' TextWrapping='Wrap' FontFamily='Consolas' FontSize='11.5' Background='Transparent' Foreground='{DynamicResource TextSecondary}' BorderThickness='0' Padding='6'/>
        </Border>
    </Grid>
</Window>";
        }
    }
}
