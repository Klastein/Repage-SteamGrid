using System;
using System.IO;
using System.Net;
using System.Text;
using System.Drawing;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Globalization;
using System.Windows.Forms;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace RepageInstaller {
  [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
  class FileOpenDialogRCW {}

  [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IFileOpenDialog {
    [PreserveSig] int Show([In] IntPtr parent);
    void SetFileTypes();
    void SetFileTypeIndex([In] uint iFileType);
    void GetFileTypeIndex(out uint piFileType);
    void Advise();
    void Unadvise();
    void SetOptions([In] uint fos);
    void GetOptions(out uint pfos);
    void SetDefaultFolder([In, MarshalAs(UnmanagedType.Interface)] IShellItem psi);
    void SetFolder([In, MarshalAs(UnmanagedType.Interface)] IShellItem psi);
    void GetFolder([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
    void GetCurrentSelection([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
    void SetFileName([In, MarshalAs(UnmanagedType.LPWStr)] string pszName);
    void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
    void SetTitle([In, MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
    void SetOkButtonLabel([In, MarshalAs(UnmanagedType.LPWStr)] string pszText);
    void SetFileNameLabel([In, MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
    void GetResult([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
  }

  [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IShellItem {
    void BindToHandler();
    void GetParent();
    void GetDisplayName([In] uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
  }

  static class Program {
    internal static string HtmlPayload = Encoding.UTF8.GetString(Convert.FromBase64String("__HTML_B64__"));
    internal static byte[] FaviconBytes = string.IsNullOrEmpty("__ICON_B64__") ? new byte[0] : Convert.FromBase64String("__ICON_B64__");
    internal static string RepoOwner = "__REPO_OWNER__";
    internal static string RepoName = "__REPO_NAME__";
    internal static string OsLocale = CultureInfo.CurrentUICulture.Name;
    internal static string SteamDir = "";
    internal static string PluginsDir = "";
    internal static bool HasMillennium = false;
    internal static string InstalledVersion = "";
    internal static string LatestVersion = "";
    internal static string ZipDownloadUrl = "";
    internal static bool IsOnline = true;
    internal static string LastError = "";
    internal static string InstallStatus = "idle";
    internal static int InstallPercent = 0;
    internal static string InstallStepCode = "connecting";
    internal static long DownloadedKb = 0;
    internal static Form MainWindow = null;
    internal static Stopwatch Clock = Stopwatch.StartNew();
    internal static StringBuilder LogBuf = new StringBuilder();
    internal static object LogLock = new object();
    internal const long MaxZipDownloadBytes = 32L * 1024L * 1024L;
    internal const long MaxZipExtractedBytes = 64L * 1024L * 1024L;
    internal const int MaxZipEntries = 64;
    internal static readonly string UserAgentStr = "RepageSteamGrid-Setup/5.0.0";
    internal static object InstallLock = new object();
    internal static object StateLock = new object();
    internal static int PickingFolderFlag = 0;
    internal static int RestartingSteamFlag = 0;
    internal static bool AutoEnabledInConfig = false;
    internal static bool DidAutoEnableThisSession = false;
    internal static bool DidUninstallThisSession = false;
    internal static bool ConfigCleanPending = false;
    internal static string CustomSelectedPath = "";
    internal static string ExpectedZipSha256 = "";
    internal static string SessionToken = Guid.NewGuid().ToString("N");
    internal static string LogFilePath = Path.Combine(Path.GetTempPath(), "Repage_SteamGrid_Setup.log");

    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetDllDirectory(string lpPathName);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName([In] string pszPath, IntPtr pbc, [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

    internal static void Log(string tag, string msg) {
      string line = string.Format("[{0:000.000}s] [{1}] {2}", Clock.Elapsed.TotalSeconds, tag, msg);
      lock (LogLock) {
        LogBuf.AppendLine(line);
        try { File.AppendAllText(LogFilePath, line + Environment.NewLine, Encoding.UTF8); } catch {}
      }
    }

    internal static string GetLocalizedSetupMsg(string key) {
      string l = (OsLocale ?? "en").Trim().ToLowerInvariant();
      string b = l.Split('-', '_')[0];
      if (key == "already_running") {
        if (b == "pt") return "O Repage SteamGrid Setup já está em execução.";
        if (b == "es") return "Repage SteamGrid Setup ya se está ejecutando.";
        if (b == "ja") return "Repage SteamGrid Setup はすでに起動しています。";
        if (b == "ko") return "Repage SteamGrid Setup이 이미 실행 중입니다.";
        if (b == "ru") return "Repage SteamGrid Setup уже запущен.";
        if (b == "fr") return "Repage SteamGrid Setup est déjà en cours d’exécution.";
        return "Repage SteamGrid Setup is already running.";
      }
      if (key == "wv2_missing") {
        if (b == "pt") return "O Microsoft Edge WebView2 Runtime é necessário para abrir o instalador.";
        if (b == "es") return "Se requiere Microsoft Edge WebView2 Runtime para abrir el instalador.";
        if (b == "ja") return "インストーラーを開くには Microsoft Edge WebView2 Runtime が必要です。";
        if (b == "ko") return "설치 프로그램을 실행하려면 Microsoft Edge WebView2 Runtime이 필요합니다.";
        if (b == "ru") return "Для запуска установщика требуется Microsoft Edge WebView2 Runtime.";
        if (b == "fr") return "Microsoft Edge WebView2 Runtime est requis pour lancer l’installateur.";
        return "Microsoft Edge WebView2 Runtime is required to run the installer.";
      }
      if (key == "pick_folder") {
        if (b == "pt") return "Selecione a pasta da Steam ou do Millennium (Steam/millennium/plugins)";
        if (b == "es") return "Selecciona la carpeta de Steam o Millennium (Steam/millennium/plugins)";
        if (b == "ja") return "Steam または Millennium のフォルダーを選択 (Steam/millennium/plugins)";
        if (b == "ko") return "Steam 또는 Millennium 폴더 선택 (Steam/millennium/plugins)";
        if (b == "ru") return "Выберите папку Steam или Millennium (Steam/millennium/plugins)";
        if (b == "fr") return "Sélectionnez le dossier Steam ou Millennium (Steam/millennium/plugins)";
        return "Select the Steam or Millennium folder (Steam/millennium/plugins)";
      }
      return key;
    }

    static void ConfigureElevatedLogPath(string candidatePath) {
      try {
        if (string.IsNullOrEmpty(candidatePath)) return;
        string full = Path.GetFullPath(candidatePath);
        if (!full.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) return;
        if (HasReparsePointInChain(full)) return;
        string dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) LogFilePath = full;
      } catch {}
    }

    [STAThread]
    static void Main(string[] args) {
      if (args != null && args.Length >= 1) {
        if (args[0] == "--elevated-install" && args.Length >= 7) {
          if (args.Length >= 8) ConfigureElevatedLogPath(args[7]);
          Environment.Exit(ExecuteElevatedInstall(args[1], args[2], args[3], args[4], args[5] == "1", args[6]));
          return;
        }
        if (args[0] == "--elevated-uninstall" && args.Length >= 3) {
          string uSid = args.Length >= 4 ? args[3] : "none";
          bool uClean = args.Length >= 5 && args[4] == "1";
          if (args.Length >= 6) ConfigureElevatedLogPath(args[5]);
          Environment.Exit(ExecuteElevatedUninstall(args[1], args[2], uSid, uClean));
          return;
        }
#if DEV_TEST
        if (args[0] == "--run-selftest") {
          try { File.WriteAllText(LogFilePath, "", Encoding.UTF8); } catch {}
          DetectSteamAndMillennium("");
          string outJson = RunDevSelfTestSuite();
          if (args.Length >= 2 && !string.IsNullOrEmpty(args[1])) {
            try { File.WriteAllText(args[1], outJson, new UTF8Encoding(false)); } catch {}
          }
          Environment.Exit(outJson.StartsWith("{\"ok\":true", StringComparison.Ordinal) ? 0 : 1);
          return;
        }
#endif
      }
      bool createdNewMutex = true;
      Mutex singleInstanceMutex = null;
      try {
        singleInstanceMutex = new Mutex(true, "Local\\RepageSteamGridSetup_SingleInstance", out createdNewMutex);
      } catch { createdNewMutex = true; }
      if (!createdNewMutex) {
        try { if (singleInstanceMutex != null) singleInstanceMutex.Dispose(); } catch {}
        MessageBox.Show(GetLocalizedSetupMsg("already_running"), "Repage SteamGrid Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }
      try {
        try { SetProcessDPIAware(); } catch {}
        try { File.WriteAllText(LogFilePath, "", Encoding.UTF8); } catch {}
        HtmlPayload = HtmlPayload.Replace("__SESSION_TOKEN__", SessionToken);
        Log("BOOT", "Repage SteamGrid Setup v5.0.0 starting (OS=" + Environment.OSVersion + ", 64Bit=" + Environment.Is64BitProcess + ", Culture=" + OsLocale + ", Log=" + LogFilePath + ")");
        AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbeddedAssembly;
        try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288; }
        catch { try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch {} }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        string loaderDir = ExtractWebView2Loader();
        if (!string.IsNullOrEmpty(loaderDir)) {
          try { SetDllDirectory(loaderDir); Log("WV2", "WebView2Loader extracted to " + loaderDir); } catch (Exception ex) { Log("WV2_ERR", ex.Message); }
        }

        DetectSteamAndMillennium("");
        int port = FindFreePort();
        HttpListener listener = new HttpListener();
        string prefix = "http://127.0.0.1:" + port + "/";
        listener.Prefixes.Add(prefix);
        listener.Start();
        Log("HTTP", "Local bridge listening on " + prefix);

        Thread serverThread = new Thread(() => RunServer(listener));
        serverThread.IsBackground = true;
        serverThread.Start();

        NativeUiRunner.Run(prefix, loaderDir);
        try { listener.Stop(); } catch {}
      } finally {
        try { if (singleInstanceMutex != null) { singleInstanceMutex.ReleaseMutex(); singleInstanceMutex.Dispose(); } } catch {}
      }
      Environment.Exit(0);
    }

    static Assembly ResolveEmbeddedAssembly(object sender, ResolveEventArgs args) {
      string simpleName = new AssemblyName(args.Name).Name + ".dll";
      using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream(simpleName)) {
        if (st == null) return null;
        byte[] data = new byte[st.Length];
        int totalRead = 0;
        while (totalRead < data.Length) {
          int n = st.Read(data, totalRead, data.Length - totalRead);
          if (n <= 0) break;
          totalRead += n;
        }
        Log("ASM", "Loaded embedded assembly " + simpleName);
        return Assembly.Load(data);
      }
    }

    static string ComputeBytesSha256(byte[] data) {
      using (var sha = System.Security.Cryptography.SHA256.Create()) {
        byte[] hash = sha.ComputeHash(data);
        StringBuilder hsb = new StringBuilder();
        foreach (byte b in hash) hsb.Append(b.ToString("x2"));
        return hsb.ToString();
      }
    }

    static string ExtractWebView2Loader() {
      try {
        using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("WebView2Loader.dll")) {
          if (st == null) return "";
          byte[] embeddedBytes = new byte[st.Length];
          int totalRead = 0;
          while (totalRead < embeddedBytes.Length) {
            int n = st.Read(embeddedBytes, totalRead, embeddedBytes.Length - totalRead);
            if (n <= 0) break;
            totalRead += n;
          }
          string expectedSha = ComputeBytesSha256(embeddedBytes);
          string shortTag = expectedSha.Substring(0, 8);
          string[] candidateDirs = new string[] {
            Path.Combine(Path.GetTempPath(), "RepageSetup_WV2_Bin_x64_" + shortTag),
            Path.Combine(Path.GetTempPath(), "RepageSetup_WV2_Bin_x64_" + shortTag + "_" + Guid.NewGuid().ToString("N").Substring(0, 6))
          };
          foreach (string dir in candidateDirs) {
            try {
              if (HasReparsePointInChain(dir)) continue;
              Directory.CreateDirectory(dir);
              if (HasReparsePointInChain(dir)) continue;
              string dllPath = Path.Combine(dir, "WebView2Loader.dll");
              if (HasReparsePointInChain(dllPath)) continue;
              if (File.Exists(dllPath)) {
                string curSha = ComputeFileSha256(dllPath);
                if (string.Equals(curSha, expectedSha, StringComparison.OrdinalIgnoreCase)) return dir;
              }
              using (FileStream fs = new FileStream(dllPath, FileMode.Create, FileAccess.Write, FileShare.None)) {
                fs.Write(embeddedBytes, 0, embeddedBytes.Length);
              }
              if (string.Equals(ComputeFileSha256(dllPath), expectedSha, StringComparison.OrdinalIgnoreCase)) return dir;
            } catch {}
          }
        }
        return "";
      } catch (Exception ex) { Log("WV2_EXTRACT_ERR", ex.Message); return ""; }
    }

    static int FindFreePort() {
      System.Net.Sockets.TcpListener l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
      l.Start();
      int port = ((IPEndPoint)l.LocalEndpoint).Port;
      l.Stop();
      return port;
    }

    internal static bool IsSteamRunning() {
      try { return Process.GetProcessesByName("steam").Length > 0; } catch { return false; }
    }

    static string FindSteamExe() {
      if (!string.IsNullOrEmpty(SteamDir)) {
        string p = Path.Combine(SteamDir, "steam.exe");
        if (File.Exists(p)) return p;
      }
      try {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey("Software\\Valve\\Steam")) {
          if (k != null) {
            object v = k.GetValue("SteamExe");
            if (v != null) {
              string p = v.ToString().Replace('/', '\\');
              if (File.Exists(p)) return p;
            }
          }
        }
      } catch {}
      try {
        foreach (Process pr in Process.GetProcessesByName("steam")) {
          try {
            string mp = pr.MainModule != null ? pr.MainModule.FileName : "";
            if (!string.IsNullOrEmpty(mp) && File.Exists(mp)) return mp;
          } catch {}
        }
      } catch {}
      return "";
    }

    static void LaunchSteamOnly() {
      Log("STEAM", "LaunchSteamOnly via explorer.exe steam://open/main");
      try {
        ProcessStartInfo epsi = new ProcessStartInfo("explorer.exe", "steam://open/main");
        epsi.UseShellExecute = false;
        Process.Start(epsi);
        return;
      } catch (Exception ex) { Log("STEAM_EXPLORER_WARN", ex.Message); }
      string exe = FindSteamExe();
      if (!string.IsNullOrEmpty(exe)) {
        try {
          ProcessStartInfo psi = new ProcessStartInfo(exe);
          psi.WorkingDirectory = Path.GetDirectoryName(exe);
          psi.UseShellExecute = true;
          Process.Start(psi);
          return;
        } catch (Exception ex) { Log("STEAM_ERR", ex.Message); }
      }
    }

    static bool IsProcessRunning(string name) {
      try { return Process.GetProcessesByName(name).Length > 0; } catch { return false; }
    }

    static bool IsSteamOrHelperRunning() {
      return IsProcessRunning("steam") || IsProcessRunning("steamwebhelper");
    }

    static void SafeShutdownSteamCore() {
      string exe = FindSteamExe();
      Log("STEAM", "SafeShutdownSteam starting (exe=" + exe + ")");
      if (!string.IsNullOrEmpty(exe)) {
        try {
          ProcessStartInfo stopPsi = new ProcessStartInfo(exe, "-shutdown");
          stopPsi.UseShellExecute = false;
          stopPsi.CreateNoWindow = true;
          stopPsi.WindowStyle = ProcessWindowStyle.Hidden;
          Process.Start(stopPsi);
        } catch (Exception ex) { Log("STEAM_SHUTDOWN_ERR", ex.Message); }
        for (int i = 0; i < 88 && IsSteamRunning(); i++) Thread.Sleep(250);
      }
      if (!IsSteamRunning() && IsProcessRunning("steamwebhelper")) {
        for (int i = 0; i < 20 && IsProcessRunning("steamwebhelper"); i++) Thread.Sleep(250);
      }
      if (IsSteamOrHelperRunning()) {
        Log("STEAM", "Graceful shutdown timed out or webhelper lingered; terminating remaining steam processes");
        foreach (string pname in new string[] { "steam", "steamwebhelper" }) {
          try {
            foreach (Process pr in Process.GetProcessesByName(pname)) {
              try { pr.Kill(); pr.WaitForExit(2000); } catch {}
            }
          } catch {}
        }
        Thread.Sleep(900);
      }
    }

    static bool SafeShutdownSteamOnly() {
      if (Interlocked.CompareExchange(ref RestartingSteamFlag, 1, 0) != 0) { Log("STEAM", "SafeShutdownSteamOnly ignored (busy)"); return !IsSteamOrHelperRunning(); }
      try {
        SafeShutdownSteamCore();
        return !IsSteamOrHelperRunning();
      } finally {
        Interlocked.Exchange(ref RestartingSteamFlag, 0);
      }
    }

    static void SafeRestartSteam() {
      if (Interlocked.CompareExchange(ref RestartingSteamFlag, 1, 0) != 0) { Log("STEAM", "SafeRestartSteam ignored (already running)"); return; }
      try {
        SafeShutdownSteamCore();
        if (DidAutoEnableThisSession && !string.IsNullOrEmpty(InstalledVersion)) {
          Thread.Sleep(250);
          if (!IsPluginEnabledInMillennium()) {
            bool reOk = SetPluginEnabledInMillennium(true);
            AutoEnabledInConfig = reOk && IsPluginEnabledInMillennium();
            Log(AutoEnabledInConfig ? "MILL_CFG" : "MILL_CFG_WARN", "Re-apply enabledPlugins while Steam closed: ok=" + reOk + ", verified=" + AutoEnabledInConfig);
          }
        } else if (DidUninstallThisSession && string.IsNullOrEmpty(InstalledVersion)) {
          Thread.Sleep(250);
          if (IsPluginEnabledInMillennium()) {
            bool clOk = SetPluginEnabledInMillennium(false);
            ConfigCleanPending = !clOk || IsPluginEnabledInMillennium();
            Log(!ConfigCleanPending ? "MILL_CFG" : "MILL_CFG_WARN", "Re-clean enabledPlugins while Steam closed: ok=" + clOk + ", stillEnabled=" + ConfigCleanPending);
          } else {
            ConfigCleanPending = false;
          }
        }
        LaunchSteamOnly();
      } finally {
        Interlocked.Exchange(ref RestartingSteamFlag, 0);
      }
    }

    static string NormalizePathCasing(string p) {
      if (string.IsNullOrEmpty(p)) return "";
      try {
        string full = Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar);
        if (full.Length >= 2 && full[1] == ':') full = char.ToUpperInvariant(full[0]) + full.Substring(1);
        string[] segs = full.Split(Path.DirectorySeparatorChar);
        for (int si = 0; si < segs.Length; si++) {
          if (segs[si].Equals("program files (x86)", StringComparison.OrdinalIgnoreCase)) segs[si] = "Program Files (x86)";
          else if (segs[si].Equals("program files", StringComparison.OrdinalIgnoreCase)) segs[si] = "Program Files";
          else if (segs[si].Equals("steam", StringComparison.OrdinalIgnoreCase)) segs[si] = "Steam";
        }
        return string.Join(Path.DirectorySeparatorChar.ToString(), segs);
      } catch { return p; }
    }

    internal static void DetectSteamAndMillennium(string customPath) {
      lock (StateLock) {
        string forcedPlugins = "";
        if (!string.IsNullOrEmpty(customPath) && Directory.Exists(customPath)) {
          string norm = NormalizePathCasing(customPath);
          string leaf = Path.GetFileName(norm);
          if (string.Equals(leaf, "repage-steamgrid", StringComparison.OrdinalIgnoreCase)) {
            forcedPlugins = Path.GetDirectoryName(norm);
            norm = Path.GetDirectoryName(forcedPlugins);
            if (string.Equals(Path.GetFileName(norm), "millennium", StringComparison.OrdinalIgnoreCase)) norm = Path.GetDirectoryName(norm);
          } else if (string.Equals(leaf, "plugins", StringComparison.OrdinalIgnoreCase)) {
            forcedPlugins = norm;
            norm = Path.GetDirectoryName(norm);
            if (string.Equals(Path.GetFileName(norm), "millennium", StringComparison.OrdinalIgnoreCase)) norm = Path.GetDirectoryName(norm);
          } else if (string.Equals(leaf, "millennium", StringComparison.OrdinalIgnoreCase)) {
            forcedPlugins = Path.Combine(norm, "plugins");
            norm = Path.GetDirectoryName(norm);
          }
          SteamDir = norm;
        } else {
          SteamDir = "";
        }
        if (string.IsNullOrEmpty(SteamDir) || !Directory.Exists(SteamDir)) {
          try {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey("Software\\Valve\\Steam")) {
              if (k != null) {
                object v = k.GetValue("SteamPath") ?? k.GetValue("SteamExe");
                if (v != null) {
                  string p = v.ToString().Replace('/', '\\');
                  if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p = Path.GetDirectoryName(p);
                  if (Directory.Exists(p)) SteamDir = NormalizePathCasing(p);
                }
              }
            }
          } catch {}
        }
        if (string.IsNullOrEmpty(SteamDir) || !Directory.Exists(SteamDir)) {
          foreach (string regSub in new string[] { "SOFTWARE\\WOW6432Node\\Valve\\Steam", "SOFTWARE\\Valve\\Steam" }) {
            try {
              using (RegistryKey k = Registry.LocalMachine.OpenSubKey(regSub)) {
                if (k != null) {
                  object v = k.GetValue("InstallPath");
                  if (v != null) {
                    string p = v.ToString().Replace('/', '\\');
                    if (Directory.Exists(p)) { SteamDir = NormalizePathCasing(p); break; }
                  }
                }
              }
            } catch {}
          }
        }
        if (string.IsNullOrEmpty(SteamDir) || !Directory.Exists(SteamDir)) {
          foreach (string d in new string[] { "C:\\Program Files (x86)\\Steam", "C:\\Program Files\\Steam", "D:\\Steam", "E:\\Steam" }) {
            if (Directory.Exists(d)) { SteamDir = d; break; }
          }
        }
        HasMillennium = false;
        InstalledVersion = "";
        PluginsDir = "";
        if (!string.IsNullOrEmpty(SteamDir) && Directory.Exists(SteamDir)) {
          string pStd = Path.Combine(SteamDir, "plugins");
          string pMill = Path.Combine(SteamDir, "millennium", "plugins");
          string millDir = Path.Combine(SteamDir, "millennium");
          bool hasLoaderDll = File.Exists(Path.Combine(SteamDir, "user32.dll")) || File.Exists(Path.Combine(SteamDir, "wsock32.dll")) || File.Exists(Path.Combine(SteamDir, "version.dll"));
          bool hasPython = File.Exists(Path.Combine(SteamDir, "python311.dll")) || File.Exists(Path.Combine(SteamDir, "python312.dll")) || File.Exists(Path.Combine(SteamDir, "python313.dll")) ||
                           File.Exists(Path.Combine(millDir, "python311.dll")) || File.Exists(Path.Combine(millDir, "python312.dll")) || File.Exists(Path.Combine(millDir, "python313.dll"));
          bool hasMillCfg = File.Exists(Path.Combine(millDir, "config", "config.json")) || File.Exists(Path.Combine(SteamDir, "ext", "config.json"));
          bool hasFramework = File.Exists(Path.Combine(SteamDir, "millennium.dll")) ||
                              File.Exists(Path.Combine(millDir, "millennium.dll")) ||
                              File.Exists(Path.Combine(millDir, "lib", "millennium.dll")) ||
                              File.Exists(Path.Combine(millDir, "bin", "millennium.dll")) ||
                              File.Exists(Path.Combine(millDir, "ext", "millennium.dll")) ||
                              File.Exists(Path.Combine(SteamDir, "ext", "millennium.dll")) ||
                              (hasLoaderDll && hasPython) ||
                              hasMillCfg ||
                              HasAnyPluginJson(pStd) ||
                              HasAnyPluginJson(pMill);

          if (!string.IsNullOrEmpty(forcedPlugins) && Directory.Exists(forcedPlugins)) {
            PluginsDir = forcedPlugins;
            HasMillennium = hasFramework || HasAnyPluginJson(forcedPlugins);
          } else if (hasFramework) {
            HasMillennium = true;
            if (Directory.Exists(Path.Combine(pMill, "repage-steamgrid"))) PluginsDir = pMill;
            else if (Directory.Exists(Path.Combine(pStd, "repage-steamgrid"))) PluginsDir = pStd;
            else if (HasAnyPluginJson(pStd) && !HasAnyPluginJson(pMill)) PluginsDir = pStd;
            else if (HasAnyPluginJson(pMill) && !HasAnyPluginJson(pStd)) PluginsDir = pMill;
            else if (Directory.Exists(pMill) || Directory.Exists(millDir)) PluginsDir = pMill;
            else PluginsDir = pStd;
          } else {
            HasMillennium = false;
            PluginsDir = "";
          }
          if (!string.IsNullOrEmpty(PluginsDir)) {
            string pjson = Path.Combine(PluginsDir, "repage-steamgrid", "plugin.json");
            if (File.Exists(pjson)) {
              try { InstalledVersion = ExtractJsonStr(File.ReadAllText(pjson, Encoding.UTF8), "version"); } catch {}
            }
          }
        }
        Log("DETECT", "SteamDir=" + SteamDir + " | PluginsDir=" + PluginsDir + " | HasMill=" + HasMillennium + " | InstalledVer=" + InstalledVersion);
      }
    }

    static string PickFolderModern(IntPtr ownerHwnd, string initialDir, string title) {
      string dlgTitle = !string.IsNullOrEmpty(title) ? title : GetLocalizedSetupMsg("pick_folder");
      try {
        IFileOpenDialog dlg = (IFileOpenDialog)new FileOpenDialogRCW();
        dlg.SetOptions(0x20 | 0x40 | 0x800);
        dlg.SetTitle(dlgTitle);
        if (!string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir)) {
          IShellItem item;
          Guid shellItemGuid = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
          SHCreateItemFromParsingName(initialDir, IntPtr.Zero, shellItemGuid, out item);
          if (item != null) dlg.SetFolder(item);
        }
        int hr = dlg.Show(ownerHwnd);
        if (hr == 0) {
          IShellItem resItem;
          dlg.GetResult(out resItem);
          if (resItem != null) {
            string path;
            resItem.GetDisplayName(0x80058000, out path);
            return path ?? "";
          }
        }
        return "";
      } catch (Exception ex) {
        Log("COM_PICKER_FALLBACK", ex.Message);
        using (FolderBrowserDialog fbd = new FolderBrowserDialog()) {
          fbd.Description = dlgTitle;
          if (!string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir)) fbd.SelectedPath = initialDir;
          return fbd.ShowDialog() == DialogResult.OK ? fbd.SelectedPath : "";
        }
      }
    }

    static string HttpGetString(string url) {
      Log("HTTP_GET", url);
      HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
      req.UserAgent = UserAgentStr;
      req.Accept = "application/vnd.github+json";
      req.AllowAutoRedirect = true;
      req.Timeout = 14000;
      using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
      using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) {
        string body = sr.ReadToEnd();
        Log("HTTP_OK", "Status=" + (int)resp.StatusCode + " Len=" + body.Length);
        return body;
      }
    }

    static bool HasAnyPluginJson(string dir) {
      if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
      try {
        foreach (string sub in Directory.GetDirectories(dir)) {
          if (File.Exists(Path.Combine(sub, "plugin.json"))) return true;
        }
      } catch {}
      return false;
    }

    static bool TryGithubWebRedirect(out string outTag, out string outZip, out string outErr) {
      outTag = ""; outZip = ""; outErr = "";
      try {
        string webUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases/latest";
        Log("GITHUB_WEB", "Fallback GET " + webUrl);
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(webUrl);
        req.UserAgent = UserAgentStr;
        req.AllowAutoRedirect = false;
        req.Timeout = 14000;
        string finalUrl = "";
        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) {
          string loc = resp.Headers["Location"];
          if (!string.IsNullOrEmpty(loc)) finalUrl = loc;
          else if (resp.ResponseUri != null) finalUrl = resp.ResponseUri.AbsoluteUri;
        }
        int tagIdx = finalUrl.IndexOf("/releases/tag/", StringComparison.OrdinalIgnoreCase);
        if (tagIdx < 0) { outErr = "Could not resolve latest release tag from GitHub."; return false; }
        string tag = finalUrl.Substring(tagIdx + "/releases/tag/".Length).Trim().Trim('/');
        int qIdx = tag.IndexOfAny(new char[] { '?', '#' });
        if (qIdx >= 0) tag = tag.Substring(0, qIdx);
        if (string.IsNullOrEmpty(tag)) { outErr = "Empty release tag from GitHub."; return false; }
        string ver = tag.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? tag.Substring(1) : tag;
        string candidateZip = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases/download/" + tag + "/Repage_SteamGrid_" + ver + ".zip";
        HttpWebRequest headReq = (HttpWebRequest)WebRequest.Create(candidateZip);
        headReq.Method = "HEAD";
        headReq.UserAgent = UserAgentStr;
        headReq.AllowAutoRedirect = true;
        headReq.Timeout = 10000;
        using (HttpWebResponse headResp = (HttpWebResponse)headReq.GetResponse()) {
          if ((int)headResp.StatusCode >= 400) { outErr = "Release ZIP asset returned HTTP " + (int)headResp.StatusCode; return false; }
        }
        outTag = tag;
        outZip = candidateZip;
        Log("GITHUB_WEB_OK", "Resolved & verified tag=" + outTag + " zip=" + outZip);
        return true;
      } catch (Exception ex) {
        outErr = ex.Message;
        Log("GITHUB_WEB_ERR", ex.Message);
        return false;
      }
    }

    static bool TryFindDigestInAssetsArray(string json, int arrStart, int arrEnd, string targetUrl, out string digestHex) {
      digestHex = "";
      int i = arrStart;
      SkipJsonWs(json, ref i);
      if (i >= arrEnd || json[i] != '[') return false;
      i++; SkipJsonWs(json, ref i);
      while (i < arrEnd && json[i] != ']') {
        int objStart = i;
        if (json[i] != '{') {
          if (!ParseJsonVal(json, ref i, 0)) break;
        } else {
          if (!ParseJsonObj(json, ref i, 0)) break;
          int us, ue;
          if (FindJsonKeyInObject(json, objStart, "browser_download_url", out us, out ue)) {
            string urlVal;
            if (TryUnescapeJsonString(json, us, ue, out urlVal) && string.Equals(urlVal, targetUrl, StringComparison.OrdinalIgnoreCase)) {
              int ds, de;
              if (FindJsonKeyInObject(json, objStart, "digest", out ds, out de)) {
                string raw;
                if (TryUnescapeJsonString(json, ds, de, out raw) && raw.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) {
                  digestHex = raw.Substring(7).Trim().ToLowerInvariant();
                }
              }
              return true;
            }
          }
        }
        SkipJsonWs(json, ref i);
        if (i < arrEnd && json[i] == ',') { i++; SkipJsonWs(json, ref i); continue; }
        break;
      }
      return false;
    }

    static string ExtractDigestForUrl(string json, string targetUrl) {
      if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(targetUrl)) return "";
      int i = 0; SkipJsonWs(json, ref i);
      if (i < json.Length && json[i] == '{') {
        int asStart, asEnd;
        if (FindJsonKeyInObject(json, i, "assets", out asStart, out asEnd)) {
          string shaHex;
          if (TryFindDigestInAssetsArray(json, asStart, asEnd, targetUrl, out shaHex)) return shaHex;
        }
      } else if (i < json.Length && json[i] == '[') {
        i++; SkipJsonWs(json, ref i);
        while (i < json.Length && json[i] != ']') {
          int relStart = i;
          if (json[i] != '{') break;
          if (!ParseJsonObj(json, ref i, 0)) break;
          int asStart, asEnd;
          if (FindJsonKeyInObject(json, relStart, "assets", out asStart, out asEnd)) {
            string shaHex;
            if (TryFindDigestInAssetsArray(json, asStart, asEnd, targetUrl, out shaHex)) return shaHex;
          }
          SkipJsonWs(json, ref i);
          if (i < json.Length && json[i] == ',') { i++; SkipJsonWs(json, ref i); continue; }
          break;
        }
      }
      return "";
    }

    static bool TryParseReleaseObject(string relJson, out string tag, out string zip, out string sha) {
      tag = ""; zip = ""; sha = "";
      if (string.IsNullOrEmpty(relJson)) return false;
      int rootObj = relJson.IndexOf('{');
      if (rootObj < 0) return false;
      int ts, te;
      if (FindJsonKeyInObject(relJson, rootObj, "tag_name", out ts, out te)) {
        TryUnescapeJsonString(relJson, ts, te, out tag);
      } else {
        tag = ExtractJsonStr(relJson, "tag_name");
      }
      zip = ExtractZipUrl(relJson);
      if (!string.IsNullOrEmpty(zip) && !IsAllowedGithubDownloadUrl(zip, false)) zip = "";
      sha = !string.IsNullOrEmpty(zip) ? ExtractDigestForUrl(relJson, zip) : "";
      return !string.IsNullOrEmpty(tag) && !string.IsNullOrEmpty(zip);
    }

    static bool TryParseFirstValidReleaseInArray(string listJson, out string tag, out string zip, out string sha) {
      tag = ""; zip = ""; sha = "";
      if (string.IsNullOrEmpty(listJson)) return false;
      int i = 0; SkipJsonWs(listJson, ref i);
      if (i >= listJson.Length || listJson[i] != '[') return false;
      i++; SkipJsonWs(listJson, ref i);
      while (i < listJson.Length && listJson[i] != ']') {
        int objStart = i;
        if (listJson[i] != '{') break;
        if (!ParseJsonObj(listJson, ref i, 0)) break;
        string relSlice = listJson.Substring(objStart, i - objStart);
        if (TryParseReleaseObject(relSlice, out tag, out zip, out sha)) return true;
        SkipJsonWs(listJson, ref i);
        if (i < listJson.Length && listJson[i] == ',') { i++; SkipJsonWs(listJson, ref i); continue; }
        break;
      }
      return false;
    }

    static void CheckGithubLatest() {
      string tag = "", zip = "", apiErr = "", sha = "";
      try {
        string json = HttpGetString("https://api.github.com/repos/" + RepoOwner + "/" + RepoName + "/releases/latest");
        TryParseReleaseObject(json, out tag, out zip, out sha);
        if (string.IsNullOrEmpty(zip)) {
          Log("GITHUB", "No zip in /releases/latest; checking /releases?per_page=10");
          string listJson = HttpGetString("https://api.github.com/repos/" + RepoOwner + "/" + RepoName + "/releases?per_page=10");
          TryParseFirstValidReleaseInArray(listJson, out tag, out zip, out sha);
        }
      } catch (Exception ex) {
        apiErr = ex.Message;
        Log("GITHUB_API_WARN", "API failed (" + apiErr + "), trying web redirect fallback...");
      }
      ExpectedZipSha256 = sha;
      if (string.IsNullOrEmpty(tag) || string.IsNullOrEmpty(zip)) {
        string wTag, wZip, wErr;
        if (TryGithubWebRedirect(out wTag, out wZip, out wErr)) {
          tag = wTag; zip = wZip; apiErr = "";
          try {
            string tagJson = HttpGetString("https://api.github.com/repos/" + RepoOwner + "/" + RepoName + "/releases/tags/" + Uri.EscapeDataString(wTag));
            string tagSha = ExtractDigestForUrl(tagJson, wZip);
            if (IsValidSha256Hex(tagSha)) ExpectedZipSha256 = tagSha;
          } catch {}
        } else if (string.IsNullOrEmpty(apiErr)) {
          apiErr = wErr;
        }
      }
      if (!string.IsNullOrEmpty(zip) && !IsAllowedGithubDownloadUrl(zip, false)) {
        Log("GITHUB_ERR", "Blocked non-official download URL from metadata: " + zip);
        zip = "";
      }
      if (!IsValidSha256Hex(ExpectedZipSha256)) {
        Log("GITHUB_SHA_WARN", "Official SHA-256 digest unavailable (install will remain blocked fail-closed).");
      }
      LatestVersion = tag.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? tag.Substring(1) : tag;
      ZipDownloadUrl = zip;
      IsOnline = !string.IsNullOrEmpty(LatestVersion) && !string.IsNullOrEmpty(ZipDownloadUrl);
      LastError = IsOnline ? "" : (!string.IsNullOrEmpty(apiErr) ? apiErr : "ZIP asset not found in latest GitHub Release.");
      Log("GITHUB_RES", "Latest=" + LatestVersion + " | Zip=" + ZipDownloadUrl + " | ShaOk=" + IsValidSha256Hex(ExpectedZipSha256) + " | Online=" + IsOnline);
    }

    static string ExtractJsonStr(string json, string key) {
      string pat = "\"" + key + "\"";
      int idx = json.IndexOf(pat, StringComparison.OrdinalIgnoreCase);
      if (idx < 0) return "";
      int colon = json.IndexOf(':', idx + pat.Length);
      if (colon < 0) return "";
      int q1 = json.IndexOf('"', colon + 1);
      int q2 = q1 >= 0 ? json.IndexOf('"', q1 + 1) : -1;
      return (q1 >= 0 && q2 > q1) ? json.Substring(q1 + 1, q2 - q1 - 1) : "";
    }

    static string ExtractZipUrl(string json) {
      int pos = 0;
      string fallback = "";
      string pat = "\"browser_download_url\"";
      while (true) {
        int idx = json.IndexOf(pat, pos, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) break;
        int colon = json.IndexOf(':', idx + pat.Length);
        int q1 = colon >= 0 ? json.IndexOf('"', colon + 1) : -1;
        int q2 = q1 >= 0 ? json.IndexOf('"', q1 + 1) : -1;
        if (q1 >= 0 && q2 > q1) {
          string u = json.Substring(q1 + 1, q2 - q1 - 1);
          if (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && u.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) {
            if (u.IndexOf("Repage_SteamGrid_", StringComparison.OrdinalIgnoreCase) >= 0) return u;
            if (string.IsNullOrEmpty(fallback)) fallback = u;
          }
        }
        pos = (q2 > idx) ? (q2 + 1) : (idx + pat.Length);
      }
      return fallback;
    }

    static string EscapeJson(string s) {
      if (string.IsNullOrEmpty(s)) return "";
      return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n");
    }

    static void ClearReadOnlyRecursive(string dir) {
      if (!Directory.Exists(dir)) return;
      try {
        foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) {
          try { File.SetAttributes(f, FileAttributes.Normal); } catch {}
        }
        foreach (string d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories)) {
          try { File.SetAttributes(d, FileAttributes.Normal); } catch {}
        }
      } catch {}
    }

    static void SafeCleanDirectoryContents(string dir) {
      if (!Directory.Exists(dir)) return;
      ClearReadOnlyRecursive(dir);
      foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) {
        try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
        catch (Exception ex) { Log("CLEAN_WARN", "Could not delete file " + f + ": " + ex.Message); }
      }
    }

    static void CopyDirectoryRecursive(string srcDir, string dstDir) {
      Directory.CreateDirectory(dstDir);
      foreach (string f in Directory.GetFiles(srcDir)) {
        string destFile = Path.Combine(dstDir, Path.GetFileName(f));
        if (File.Exists(destFile)) { try { File.SetAttributes(destFile, FileAttributes.Normal); } catch {} }
        File.Copy(f, destFile, true);
      }
      foreach (string d in Directory.GetDirectories(srcDir)) {
        CopyDirectoryRecursive(d, Path.Combine(dstDir, Path.GetFileName(d)));
      }
    }

    static bool IsFileLockedException(Exception ex) {
      if (ex == null) return false;
      string m = (ex.Message ?? "").ToLowerInvariant();
      if (m.Contains("err_install_locked") || m.Contains("err_uninstall_locked")) return true;
      int code = Marshal.GetHRForException(ex) & 0xFFFF;
      if (code == 32 || code == 33) return true;
      return m.Contains("being used by another process") || m.Contains("sendo usado por outro processo") || m.Contains("sharing violation");
    }

    static int CheckDirectoryLocks(string dir) {
      int locked = 0;
      if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
      foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) {
        try {
          FileAttributes attrs = File.GetAttributes(f);
          if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, attrs & ~FileAttributes.ReadOnly);
          using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {}
        } catch (UnauthorizedAccessException uaEx) {
          if (IsFileLockedException(uaEx)) { locked++; Log("PRECHECK_LOCK", "Locked file: " + f); }
        } catch (Exception ex) {
          if (IsFileLockedException(ex)) {
            locked++;
            Log("PRECHECK_LOCK", "File in use: " + f + " (" + ex.Message + ")");
          }
        }
      }
      return locked;
    }

    static int CleanDirectoryCountFailures(string dir) {
      int failed = 0;
      if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
      try { ClearReadOnlyRecursive(dir); } catch {}
      foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) {
        try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
        catch (Exception ex) { failed++; Log("CLEAN_LOCK", "Failed to remove " + f + ": " + ex.Message); }
      }
      string[] dirs = Directory.GetDirectories(dir, "*", SearchOption.AllDirectories);
      Array.Sort(dirs, (a, b) => b.Length.CompareTo(a.Length));
      foreach (string d in dirs) {
        try { Directory.Delete(d, false); } catch {}
      }
      return failed;
    }

    static string ComputeFileSha256(string filePath) {
      using (var sha = System.Security.Cryptography.SHA256.Create())
      using (FileStream sfs = new FileStream(filePath, FileMode.Open, FileAccess.Read)) {
        byte[] hash = sha.ComputeHash(sfs);
        StringBuilder hsb = new StringBuilder();
        foreach (byte b in hash) hsb.Append(b.ToString("x2"));
        return hsb.ToString();
      }
    }

    static string FindMillenniumConfigPath() {
      if (string.IsNullOrEmpty(SteamDir) || !Directory.Exists(SteamDir)) return null;
      string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
      string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
      string[] candidates = new string[] {
        Path.Combine(SteamDir, "millennium", "config", "config.json"),
        Path.Combine(SteamDir, "ext", "config.json"),
        Path.Combine(SteamDir, "ext", "data", "config.json"),
        !string.IsNullOrEmpty(appData) ? Path.Combine(appData, "Millennium", "config.json") : "",
        !string.IsNullOrEmpty(localAppData) ? Path.Combine(localAppData, "Millennium", "config.json") : ""
      };
      foreach (string c in candidates) { if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c; }
      return null;
    }

    static string ResolveMillenniumConfigPathForWrite() {
      string existing = FindMillenniumConfigPath();
      if (!string.IsNullOrEmpty(existing)) return existing;
      if (string.IsNullOrEmpty(SteamDir) || !Directory.Exists(SteamDir)) return null;
      string millDir = Path.Combine(SteamDir, "millennium");
      if (Directory.Exists(millDir)) return Path.Combine(millDir, "config", "config.json");
      string extDir = Path.Combine(SteamDir, "ext");
      if (Directory.Exists(extDir)) return Path.Combine(extDir, "config.json");
      if (!string.IsNullOrEmpty(PluginsDir)) {
        string pParent = Path.GetDirectoryName(PluginsDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!string.IsNullOrEmpty(pParent) && string.Equals(Path.GetFileName(pParent), "millennium", StringComparison.OrdinalIgnoreCase)) {
          return Path.Combine(pParent, "config", "config.json");
        }
      }
      return null;
    }

    static void GrantConfigAccessLeastPrivilege(string cfgPath, string ownerSid) {
      try {
        if (string.IsNullOrEmpty(cfgPath) || !File.Exists(cfgPath) || HasReparsePointInChain(cfgPath)) return;
        if (string.IsNullOrEmpty(ownerSid) || ownerSid == "none") return;
        var sid = new System.Security.Principal.SecurityIdentifier(ownerSid);
        var fs = File.GetAccessControl(cfgPath);
        fs.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(sid, System.Security.AccessControl.FileSystemRights.Modify, System.Security.AccessControl.AccessControlType.Allow));
        File.SetAccessControl(cfgPath, fs);
        Log("ACL_OK", "Granted file-only Modify permission on " + cfgPath);
      } catch (Exception ex) {
        Log("ACL_WARN", "Could not update file ACL on " + cfgPath + ": " + ex.Message);
      }
    }

    static bool TryUnescapeJsonString(string s, int quoteStart, int quoteEnd, out string decoded) {
      decoded = "";
      if (quoteStart < 0 || quoteEnd <= quoteStart + 1 || s[quoteStart] != '"' || s[quoteEnd - 1] != '"') return false;
      StringBuilder sb = new StringBuilder(quoteEnd - quoteStart - 2);
      int i = quoteStart + 1, lim = quoteEnd - 1;
      while (i < lim) {
        char c = s[i++];
        if (c < 0x20) return false;
        if (c != '\\') { sb.Append(c); continue; }
        if (i >= lim) return false;
        char e = s[i++];
        if (e == '"') sb.Append('"');
        else if (e == '\\') sb.Append('\\');
        else if (e == '/') sb.Append('/');
        else if (e == 'b') sb.Append('\b');
        else if (e == 'f') sb.Append('\f');
        else if (e == 'n') sb.Append('\n');
        else if (e == 'r') sb.Append('\r');
        else if (e == 't') sb.Append('\t');
        else if (e == 'u') {
          if (i + 4 > lim) return false;
          string hex = s.Substring(i, 4);
          int code;
          try { code = Convert.ToInt32(hex, 16); } catch { return false; }
          sb.Append((char)code);
          i += 4;
        } else return false;
      }
      decoded = sb.ToString();
      return true;
    }

    static bool TryParseJsonStringArray(string s, int arrStart, int arrEnd, out System.Collections.Generic.List<string> items) {
      items = new System.Collections.Generic.List<string>();
      int i = arrStart;
      SkipJsonWs(s, ref i);
      if (i >= arrEnd || s[i] != '[') return false;
      i++; SkipJsonWs(s, ref i);
      if (i < arrEnd && s[i] == ']') { i++; return i == arrEnd; }
      while (i < arrEnd) {
        SkipJsonWs(s, ref i);
        int ss = i;
        if (!ParseJsonStr(s, ref i) || i > arrEnd) return false;
        string val;
        if (!TryUnescapeJsonString(s, ss, i, out val)) return false;
        if (!string.IsNullOrEmpty(val) && !items.Exists(x => string.Equals(x, val, StringComparison.OrdinalIgnoreCase))) items.Add(val);
        SkipJsonWs(s, ref i);
        if (i < arrEnd && s[i] == ',') { i++; continue; }
        if (i < arrEnd && s[i] == ']') { i++; return i == arrEnd; }
        return false;
      }
      return false;
    }

    static void SkipJsonWs(string s, ref int i) {
      while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
    }

    static bool ParseJsonStr(string s, ref int i) {
      if (i >= s.Length || s[i] != '"') return false;
      i++;
      while (i < s.Length) {
        char c = s[i++];
        if (c == '"') return true;
        if (c < 0x20) return false;
        if (c == '\\') {
          if (i >= s.Length) return false;
          char e = s[i++];
          if (e == '"' || e == '\\' || e == '/' || e == 'b' || e == 'f' || e == 'n' || e == 'r' || e == 't') continue;
          if (e == 'u') {
            if (i + 4 > s.Length) return false;
            for (int k = 0; k < 4; k++) {
              char h = s[i++];
              bool ok = (h >= '0' && h <= '9') || (h >= 'a' && h <= 'f') || (h >= 'A' && h <= 'F');
              if (!ok) return false;
            }
            continue;
          }
          return false;
        }
      }
      return false;
    }

    static bool ParseJsonNum(string s, ref int i) {
      if (i < s.Length && s[i] == '-') i++;
      if (i >= s.Length) return false;
      if (s[i] == '0') { i++; } else if (s[i] >= '1' && s[i] <= '9') { while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++; } else return false;
      if (i < s.Length && s[i] == '.') {
        i++; if (i >= s.Length || s[i] < '0' || s[i] > '9') return false;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
      }
      if (i < s.Length && (s[i] == 'e' || s[i] == 'E')) {
        i++; if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
        if (i >= s.Length || s[i] < '0' || s[i] > '9') return false;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
      }
      return true;
    }

    static bool ParseJsonVal(string s, ref int i, int depth) {
      if (depth > 32) return false;
      SkipJsonWs(s, ref i);
      if (i >= s.Length) return false;
      char c = s[i];
      if (c == '{') return ParseJsonObj(s, ref i, depth + 1);
      if (c == '[') return ParseJsonArr(s, ref i, depth + 1);
      if (c == '"') return ParseJsonStr(s, ref i);
      if (c == '-' || (c >= '0' && c <= '9')) return ParseJsonNum(s, ref i);
      if (i + 4 <= s.Length && s.Substring(i, 4) == "true") { i += 4; return true; }
      if (i + 5 <= s.Length && s.Substring(i, 5) == "false") { i += 5; return true; }
      if (i + 4 <= s.Length && s.Substring(i, 4) == "null") { i += 4; return true; }
      return false;
    }

    static bool ParseJsonArr(string s, ref int i, int depth) {
      if (i >= s.Length || s[i] != '[') return false;
      i++; SkipJsonWs(s, ref i);
      if (i < s.Length && s[i] == ']') { i++; return true; }
      while (i < s.Length) {
        if (!ParseJsonVal(s, ref i, depth)) return false;
        SkipJsonWs(s, ref i);
        if (i < s.Length && s[i] == ',') { i++; continue; }
        if (i < s.Length && s[i] == ']') { i++; return true; }
        return false;
      }
      return false;
    }

    static bool ParseJsonObj(string s, ref int i, int depth) {
      if (i >= s.Length || s[i] != '{') return false;
      i++; SkipJsonWs(s, ref i);
      if (i < s.Length && s[i] == '}') { i++; return true; }
      while (i < s.Length) {
        SkipJsonWs(s, ref i);
        if (!ParseJsonStr(s, ref i)) return false;
        SkipJsonWs(s, ref i);
        if (i >= s.Length || s[i] != ':') return false;
        i++;
        if (!ParseJsonVal(s, ref i, depth)) return false;
        SkipJsonWs(s, ref i);
        if (i < s.Length && s[i] == ',') { i++; continue; }
        if (i < s.Length && s[i] == '}') { i++; return true; }
        return false;
      }
      return false;
    }

    static bool IsValidJsonObject(string s) {
      if (string.IsNullOrEmpty(s)) return false;
      int i = 0; SkipJsonWs(s, ref i);
      if (i >= s.Length || s[i] != '{') return false;
      if (!ParseJsonObj(s, ref i, 0)) return false;
      SkipJsonWs(s, ref i);
      return i == s.Length;
    }

    static bool FindJsonKeyInObject(string s, int objStart, string targetKey, out int valStart, out int valEnd) {
      valStart = -1; valEnd = -1;
      int i = objStart;
      SkipJsonWs(s, ref i);
      if (i >= s.Length || s[i] != '{') return false;
      i++; SkipJsonWs(s, ref i);
      if (i < s.Length && s[i] == '}') return false;
      while (i < s.Length) {
        SkipJsonWs(s, ref i);
        int ks = i;
        if (!ParseJsonStr(s, ref i)) return false;
        string keyName;
        if (!TryUnescapeJsonString(s, ks, i, out keyName)) return false;
        SkipJsonWs(s, ref i);
        if (i >= s.Length || s[i] != ':') return false;
        i++; SkipJsonWs(s, ref i);
        int vs = i;
        if (!ParseJsonVal(s, ref i, 0)) return false;
        int ve = i;
        if (string.Equals(keyName, targetKey, StringComparison.OrdinalIgnoreCase)) {
          valStart = vs; valEnd = ve; return true;
        }
        SkipJsonWs(s, ref i);
        if (i < s.Length && s[i] == ',') { i++; continue; }
        return false;
      }
      return false;
    }

    static bool BytesEqual(byte[] a, byte[] b) {
      if (a == null || b == null || a.Length != b.Length) return false;
      for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
      return true;
    }

    static bool IsPluginEnabledInMillennium() {
      try {
        string cfgPath = FindMillenniumConfigPath();
        if (string.IsNullOrEmpty(cfgPath)) return false;
        if (new FileInfo(cfgPath).Length > 4 * 1024 * 1024) return false;
        string raw = File.ReadAllText(cfgPath, Encoding.UTF8).TrimStart('\uFEFF');
        if (!IsValidJsonObject(raw)) return false;
        int rootObj = raw.IndexOf('{'), ps, pe, es = -1, ee = -1;
        bool foundArr = false;
        if (FindJsonKeyInObject(raw, rootObj, "plugins", out ps, out pe)) foundArr = FindJsonKeyInObject(raw, ps, "enabledPlugins", out es, out ee);
        if (!foundArr) foundArr = FindJsonKeyInObject(raw, rootObj, "enabledPlugins", out es, out ee);
        if (!foundArr) return false;
        System.Collections.Generic.List<string> parsedItems;
        if (!TryParseJsonStringArray(raw, es, ee, out parsedItems)) return false;
        foreach (string item in parsedItems) {
          if (string.Equals(item, "repage-steamgrid", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
      } catch { return false; }
    }

    static string MapElevatedInstallExitCode(int exitCode) {
      if (exitCode == -3) return "ERR_ELEVATION_CANCELLED";
      if (exitCode == 3) return "ERR_INSTALL_LOCKED";
      return "ERR_INSTALL_FAILED";
    }

    static bool CanWriteToDirectory(string dirPath) {
      try {
        string probeDir = dirPath;
        while (!string.IsNullOrEmpty(probeDir) && !Directory.Exists(probeDir)) {
          probeDir = Path.GetDirectoryName(probeDir);
        }
        if (string.IsNullOrEmpty(probeDir) || !Directory.Exists(probeDir)) return false;
        string testFile = Path.Combine(probeDir, ".repage_wtest_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp");
        File.WriteAllText(testFile, "1");
        File.Delete(testFile);
        return true;
      } catch {
        return false;
      }
    }

    static bool IsValidSha256Hex(string sha) {
      if (string.IsNullOrEmpty(sha) || sha.Length != 64) return false;
      for (int i = 0; i < sha.Length; i++) {
        char c = sha[i];
        bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        if (!ok) return false;
      }
      return true;
    }

    static bool IsReparsePoint(string path) {
      try {
        if (string.IsNullOrEmpty(path)) return false;
        if (File.Exists(path) || Directory.Exists(path)) {
          return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
      } catch { return true; }
      return false;
    }

    static bool HasReparsePointInChain(string path) {
      try {
        if (string.IsNullOrEmpty(path)) return false;
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string root = (Path.GetPathRoot(full) ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string cur = full;
        while (!string.IsNullOrEmpty(cur) && cur.Length > root.Length) {
          if (IsReparsePoint(cur)) return true;
          string parent = Path.GetDirectoryName(cur);
          if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase)) break;
          cur = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
      } catch { return true; }
      return false;
    }

    static bool IsAllowedGithubDownloadUrl(string url, bool allowAssetHost) {
      try {
        Uri u;
        if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
        if (!string.Equals(u.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        string host = (u.Host ?? "").ToLowerInvariant();
        if (host == "github.com") {
          return u.AbsolutePath.StartsWith("/" + RepoOwner + "/" + RepoName + "/releases/download/", StringComparison.OrdinalIgnoreCase);
        }
        if (allowAssetHost && host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)) return true;
      } catch {}
      return false;
    }

    static bool IsValidElevatedPluginTarget(string dstTarget, string steamRoot, out string reason) {
      reason = "";
      try {
        if (string.IsNullOrEmpty(dstTarget) || string.IsNullOrEmpty(steamRoot)) { reason = "empty_arg"; return false; }
        string fullTarget = Path.GetFullPath(dstTarget).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fullSteam = Path.GetFullPath(steamRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string folderName = Path.GetFileName(fullTarget);
        if (!string.Equals(folderName, "repage-steamgrid", StringComparison.OrdinalIgnoreCase)) { reason = "invalid_folder_name"; return false; }
        string parentDir = Path.GetDirectoryName(fullTarget);
        if (string.IsNullOrEmpty(parentDir) || !string.Equals(Path.GetFileName(parentDir), "plugins", StringComparison.OrdinalIgnoreCase)) { reason = "invalid_parent_dir"; return false; }
        string grandParent = Path.GetDirectoryName(parentDir) ?? "";
        if (string.IsNullOrEmpty(grandParent) || string.Equals(grandParent.TrimEnd(Path.DirectorySeparatorChar), Path.GetPathRoot(fullTarget).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) {
          reason = "drive_root_blocked"; return false;
        }
        string lowTarget = fullTarget.ToLowerInvariant();
        string winDir = (Environment.GetFolderPath(Environment.SpecialFolder.Windows) ?? "").ToLowerInvariant();
        string progData = (Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) ?? "").ToLowerInvariant();
        if ((!string.IsNullOrEmpty(winDir) && lowTarget.StartsWith(winDir)) || (!string.IsNullOrEmpty(progData) && lowTarget.StartsWith(progData)) || lowTarget.Contains("\\system32\\") || lowTarget.Contains("\\syswow64\\")) {
          reason = "system_dir_blocked"; return false;
        }
        if (HasReparsePointInChain(fullSteam) || HasReparsePointInChain(fullTarget)) { reason = "reparse_point_blocked"; return false; }
        if (!Directory.Exists(fullSteam) || !File.Exists(Path.Combine(fullSteam, "steam.exe"))) { reason = "steam_exe_missing"; return false; }
        string allowed1 = Path.GetFullPath(Path.Combine(fullSteam, "plugins")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string allowed2 = Path.GetFullPath(Path.Combine(fullSteam, "millennium", "plugins")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        bool underSteam = string.Equals(parentDir, allowed1, StringComparison.OrdinalIgnoreCase) || string.Equals(parentDir, allowed2, StringComparison.OrdinalIgnoreCase);
        bool hasRealCtx = Directory.Exists(parentDir) && (File.Exists(Path.Combine(grandParent, "steam.exe")) || File.Exists(Path.Combine(grandParent, "millennium.dll")) || File.Exists(Path.Combine(grandParent, "config", "config.json")));
        if (!underSteam && !hasRealCtx) { reason = "outside_steam_plugins"; return false; }
        return true;
      } catch (Exception ex) {
        reason = ex.Message;
        return false;
      }
    }

    static readonly System.Collections.Generic.HashSet<string> AllowedPluginExtensions = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      ".json", ".js", ".mjs", ".css", ".html", ".lua", ".md", ".txt", ".sh",
      ".png", ".jpg", ".jpeg", ".webp", ".svg", ".ico", ".gif", ".woff", ".woff2", ".map"
    };
    static readonly System.Collections.Generic.HashSet<string> AllowedExactPluginNames = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      "LICENSE", "NOTICE", "CHANGELOG", ".gitignore", ".gitattributes"
    };

    static bool IsAllowedPluginEntryPath(string relPath) {
      if (string.IsNullOrEmpty(relPath)) return false;
      if (relPath.Contains(":")) return false;
      for (int i = 0; i < relPath.Length; i++) {
        if (relPath[i] < 0x20) return false;
      }
      string[] segs = relPath.Split('/');
      for (int i = 0; i < segs.Length; i++) {
        string seg = segs[i];
        if (string.IsNullOrEmpty(seg) || seg == "." || seg == "..") return false;
        if (seg.EndsWith(" ") || (seg.EndsWith(".") && !AllowedExactPluginNames.Contains(seg))) return false;
      }
      string fileName = segs[segs.Length - 1];
      if (AllowedExactPluginNames.Contains(fileName)) return true;
      string ext = Path.GetExtension(fileName);
      return !string.IsNullOrEmpty(ext) && AllowedPluginExtensions.Contains(ext);
    }

    static HttpWebResponse OpenValidatedDownloadResponse(string initialUrl) {
      string currentUrl = initialUrl;
      for (int hop = 0; hop <= 5; hop++) {
        if (!IsAllowedGithubDownloadUrl(currentUrl, hop > 0)) {
          Log("DOWNLOAD_BLOCKED", "Blocked untrusted download URL at hop " + hop + ": " + currentUrl);
          throw new Exception("ERR_UNTRUSTED_TARGET");
        }
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(currentUrl);
        req.UserAgent = UserAgentStr;
        req.AllowAutoRedirect = false;
        req.Timeout = 35000;
        HttpWebResponse resp = (HttpWebResponse)req.GetResponse();
        int code = (int)resp.StatusCode;
        if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308) {
          string loc = resp.Headers["Location"];
          resp.Close();
          if (string.IsNullOrEmpty(loc)) throw new Exception("ERR_UNTRUSTED_TARGET");
          Uri baseUri = new Uri(currentUrl);
          Uri nextUri;
          if (!Uri.TryCreate(baseUri, loc, out nextUri)) throw new Exception("ERR_UNTRUSTED_TARGET");
          currentUrl = nextUri.AbsoluteUri;
          continue;
        }
        if (code >= 400) {
          resp.Close();
          throw new Exception("HTTP " + code);
        }
        if (resp.ResponseUri != null && !IsAllowedGithubDownloadUrl(resp.ResponseUri.AbsoluteUri, true)) {
          resp.Close();
          throw new Exception("ERR_UNTRUSTED_TARGET");
        }
        return resp;
      }
      throw new Exception("ERR_UNTRUSTED_TARGET");
    }

    static int ExtractAndVerifyZipToDir(string zipPath, string expectedSha256, string destDir, out string outZipSha256) {
      if (!IsValidSha256Hex(expectedSha256)) {
        Log("SHA256_MISSING", "Refusing unverified ZIP extraction: official release SHA-256 digest unavailable.");
        throw new Exception("ERR_SHA256_MISSING");
      }
      if (HasReparsePointInChain(zipPath) || HasReparsePointInChain(destDir)) throw new Exception("ERR_INVALID_ZIP");
      byte[] headBytes = new byte[4];
      using (FileStream pfs = new FileStream(zipPath, FileMode.Open, FileAccess.Read)) {
        if (pfs.Length > MaxZipDownloadBytes) throw new Exception("ERR_DOWNLOAD_TOO_LARGE");
        if (pfs.Length < 1024 || pfs.Read(headBytes, 0, 4) < 4 || headBytes[0] != 0x50 || headBytes[1] != 0x4B || headBytes[2] != 0x03 || headBytes[3] != 0x04) {
          throw new Exception("ERR_INVALID_ZIP");
        }
      }
      outZipSha256 = ComputeFileSha256(zipPath);
      if (!string.Equals(outZipSha256, expectedSha256, StringComparison.OrdinalIgnoreCase)) {
        throw new Exception("ERR_SHA256_MISMATCH");
      }
      Log("SHA256_OK", "Verified SHA-256: " + outZipSha256);
      if (Directory.Exists(destDir)) { SafeCleanDirectoryContents(destDir); try { Directory.Delete(destDir, true); } catch {} }
      Directory.CreateDirectory(destDir);
      string fullPrefix = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
      int extractedCount = 0;
      int entryCount = 0;
      long actualExtractedTotal = 0;
      using (ZipArchive za = ZipFile.OpenRead(zipPath)) {
        foreach (ZipArchiveEntry entry in za.Entries) {
          if (++entryCount > MaxZipEntries) throw new Exception("ERR_INVALID_ZIP");
          if (entry.Length < 0 || entry.Length > MaxZipExtractedBytes) throw new Exception("ERR_DOWNLOAD_TOO_LARGE");
          string rawName = (entry.FullName ?? "").Replace('\\', '/').TrimStart('/');
          if (string.IsNullOrEmpty(rawName) || rawName.EndsWith("/")) continue;
          if (rawName.Contains("..")) {
            Log("ZIP_BLOCKED", "Blocked path traversal entry: " + entry.FullName);
            throw new Exception("ERR_INVALID_ZIP");
          }
          string fullName = rawName;
          if (fullName.StartsWith("repage-steamgrid/", StringComparison.OrdinalIgnoreCase)) {
            fullName = fullName.Substring("repage-steamgrid/".Length);
          }
          if (!IsAllowedPluginEntryPath(fullName)) {
            Log("ZIP_BLOCKED", "Blocked disallowed entry in ZIP archive: " + entry.FullName);
            throw new Exception("ERR_INVALID_ZIP");
          }
          string destPath = Path.GetFullPath(Path.Combine(destDir, fullName.Replace('/', Path.DirectorySeparatorChar)));
          if (!destPath.StartsWith(fullPrefix, StringComparison.OrdinalIgnoreCase)) {
            Log("ZIP_BLOCKED", "Blocked ZipSlip entry: " + entry.FullName);
            throw new Exception("ERR_INVALID_ZIP");
          }
          string destParent = Path.GetDirectoryName(destPath);
          if (!string.IsNullOrEmpty(destParent)) Directory.CreateDirectory(destParent);
          using (Stream es = entry.Open())
          using (FileStream outFs = new FileStream(destPath, FileMode.Create, FileAccess.Write)) {
            byte[] xBuf = new byte[16384];
            int xr;
            while ((xr = es.Read(xBuf, 0, xBuf.Length)) > 0) {
              actualExtractedTotal += xr;
              if (actualExtractedTotal > MaxZipExtractedBytes) throw new Exception("ERR_DOWNLOAD_TOO_LARGE");
              outFs.Write(xBuf, 0, xr);
            }
          }
          extractedCount++;
        }
      }
      if (!File.Exists(Path.Combine(destDir, "plugin.json")) ||
          !File.Exists(Path.Combine(destDir, "backend", "main.lua")) ||
          !File.Exists(Path.Combine(destDir, ".millennium", "dist", "index.js"))) {
        throw new Exception("ERR_MISSING_FILES");
      }
      return extractedCount;
    }

    static void RollbackPluginDirectory(string targetPluginDir, string backupDir, bool hadExisting) {
      try {
        if (hadExisting && Directory.Exists(backupDir)) {
          if (Directory.Exists(targetPluginDir)) CleanDirectoryCountFailures(targetPluginDir);
          CopyDirectoryRecursive(backupDir, targetPluginDir);
          Log("ROLLBACK_OK", "Cleaned partial state and restored backup cleanly");
        } else if (!hadExisting && Directory.Exists(targetPluginDir)) {
          CleanDirectoryCountFailures(targetPluginDir);
          try { Directory.Delete(targetPluginDir, true); } catch {}
          Log("ROLLBACK_OK", "Removed partial fresh-install directory");
        }
      } catch (Exception rbEx) {
        Log("ROLLBACK_ERR", rbEx.Message);
      }
    }

    static string BuildElevatedInstallArgs(string tmpZip, string verifiedZipSha, string targetPluginDir, string steamRoot, bool cleanFirst, string sidArg) {
      return "--elevated-install " +
        QuoteWindowsArg(tmpZip) + " " +
        QuoteWindowsArg(verifiedZipSha) + " " +
        QuoteWindowsArg(targetPluginDir) + " " +
        QuoteWindowsArg(steamRoot) + " " +
        (cleanFirst ? "1" : "0") + " " +
        QuoteWindowsArg(sidArg) + " " +
        QuoteWindowsArg(LogFilePath);
    }

    static void RunInstallWorker(bool cleanFirst) {
      InstallStatus = "running";
      InstallPercent = 6;
      InstallStepCode = "connecting";
      DownloadedKb = 0;
      LastError = "";
      string txId = Guid.NewGuid().ToString("N").Substring(0, 6);
      string tmpZip = Path.Combine(Path.GetTempPath(), "Repage_Install_" + txId + ".zip");
      string stageDir = "";
      string backupDir = "";
      ConfigCleanPending = false;
      Log("INSTALL", "Starting transactional install worker (cleanFirst=" + cleanFirst + ", tx=" + txId + ")");
      try {
        if (string.IsNullOrEmpty(ZipDownloadUrl) || !IsValidSha256Hex(ExpectedZipSha256)) CheckGithubLatest();
        if (!IsOnline || string.IsNullOrEmpty(ZipDownloadUrl)) throw new Exception("Could not fetch release package URL from GitHub.");
        if (!IsValidSha256Hex(ExpectedZipSha256)) throw new Exception("ERR_SHA256_MISSING");
        if (!IsAllowedGithubDownloadUrl(ZipDownloadUrl, false)) throw new Exception("ERR_UNTRUSTED_TARGET");
        string basePlugins = !string.IsNullOrEmpty(PluginsDir) ? PluginsDir : Path.Combine(SteamDir, "plugins");
        if (string.IsNullOrEmpty(SteamDir) || !Directory.Exists(SteamDir)) throw new Exception("ERR_INVALID_STEAM");
        string targetPluginDir = Path.Combine(basePlugins, "repage-steamgrid");
        if (HasReparsePointInChain(SteamDir) || HasReparsePointInChain(basePlugins) || HasReparsePointInChain(targetPluginDir)) {
          Log("INSTALL_BLOCKED", "Blocked reparse point in target chain: " + targetPluginDir);
          throw new Exception("ERR_UNTRUSTED_TARGET");
        }

        Log("DOWNLOAD", "Downloading " + ZipDownloadUrl + " -> " + tmpZip);
        using (HttpWebResponse resp = OpenValidatedDownloadResponse(ZipDownloadUrl)) {
          if (resp.ContentLength > MaxZipDownloadBytes) {
            Log("DOWNLOAD_ERR", "ContentLength exceeds 32 MB limit: " + resp.ContentLength);
            throw new Exception("ERR_DOWNLOAD_TOO_LARGE");
          }
          using (Stream rs = resp.GetResponseStream())
          using (FileStream fs = new FileStream(tmpZip, FileMode.Create, FileAccess.Write)) {
            long total = resp.ContentLength > 0 ? resp.ContentLength : 450000;
            byte[] buf = new byte[16384];
            long readSum = 0;
            int r;
            while ((r = rs.Read(buf, 0, buf.Length)) > 0) {
              if (readSum + r > MaxZipDownloadBytes) {
                Log("DOWNLOAD_ERR", "Streaming download exceeded 32 MB limit.");
                throw new Exception("ERR_DOWNLOAD_TOO_LARGE");
              }
              fs.Write(buf, 0, r);
              readSum += r;
              DownloadedKb = readSum / 1024;
              InstallStepCode = "downloading";
              InstallPercent = 8 + (int)Math.Min(66, (readSum * 66) / Math.Max(1, total));
            }
            Log("DOWNLOAD_OK", "Downloaded " + readSum + " bytes");
          }
        }

        InstallPercent = 82;
        InstallStepCode = "extracting";
        stageDir = Path.Combine(Path.GetTempPath(), "Repage_Stage_" + txId);
        backupDir = Path.Combine(Path.GetTempPath(), "Repage_Bak_" + txId);

        string verifiedZipSha = "";
        int extractedCount = ExtractAndVerifyZipToDir(tmpZip, ExpectedZipSha256, stageDir, out verifiedZipSha);
        Log("STAGE_OK", "Staged & verified " + extractedCount + " files in " + stageDir);

        bool hadExisting = Directory.Exists(targetPluginDir);
        bool directWritable = hadExisting ? CanWriteToDirectory(targetPluginDir) : CanWriteToDirectory(basePlugins);
        bool usedElevation = false;
        string ownerSid = "";
        try { var id = System.Security.Principal.WindowsIdentity.GetCurrent(); if (id != null && id.User != null) ownerSid = id.User.Value; } catch {}
        string sidArg = string.IsNullOrEmpty(ownerSid) ? "none" : ownerSid;

        if (!directWritable) {
          Log("UAC_ELEVATE", "Target requires administrator access; requesting UAC elevation before modifying files...");
          usedElevation = true;
          int exitCode = RunElevatedSelf(BuildElevatedInstallArgs(tmpZip, verifiedZipSha, targetPluginDir, SteamDir, cleanFirst, sidArg));
          if (exitCode != 0) throw new Exception(MapElevatedInstallExitCode(exitCode));
        } else {
          if (hadExisting && CheckDirectoryLocks(targetPluginDir) > 0) {
            throw new Exception("ERR_INSTALL_LOCKED");
          }
          if (hadExisting) {
            if (Directory.Exists(backupDir)) { SafeCleanDirectoryContents(backupDir); try { Directory.Delete(backupDir, true); } catch {} }
            try { CopyDirectoryRecursive(targetPluginDir, backupDir); } catch (Exception bkEx) { Log("BACKUP_WARN", bkEx.Message); }
          }
          try {
            Directory.CreateDirectory(targetPluginDir);
            if (cleanFirst && hadExisting) {
              int lockCount = CleanDirectoryCountFailures(targetPluginDir);
              if (lockCount > 0) throw new IOException("ERR_INSTALL_LOCKED");
            }
            CopyDirectoryRecursive(stageDir, targetPluginDir);
            GrantOwnerModifyPermission(targetPluginDir, ownerSid);
          } catch (UnauthorizedAccessException uaEx) {
            if (IsFileLockedException(uaEx)) {
              Log("INSTALL_LOCKED", "Access denied due to locked file: " + uaEx.Message);
              RollbackPluginDirectory(targetPluginDir, backupDir, hadExisting);
              throw new Exception("ERR_INSTALL_LOCKED");
            }
            Log("UAC_ELEVATE", "Direct write denied (" + uaEx.Message + "); requesting UAC elevation...");
            usedElevation = true;
            int exitCode = RunElevatedSelf(BuildElevatedInstallArgs(tmpZip, verifiedZipSha, targetPluginDir, SteamDir, cleanFirst, sidArg));
            if (exitCode != 0) {
              RollbackPluginDirectory(targetPluginDir, backupDir, hadExisting);
              throw new Exception(MapElevatedInstallExitCode(exitCode));
            }
          } catch (Exception applyEx) {
            Log("ROLLBACK", "Apply failed (" + applyEx.Message + "), rolling back...");
            RollbackPluginDirectory(targetPluginDir, backupDir, hadExisting);
            if (IsFileLockedException(applyEx)) throw new Exception("ERR_INSTALL_LOCKED");
            throw new Exception("ERR_INSTALL_FAILED");
          }
        }
        if (usedElevation) {
          DidUninstallThisSession = false;
          AutoEnabledInConfig = IsPluginEnabledInMillennium();
          if (!hadExisting) DidAutoEnableThisSession = true;
          Log("MILL_CFG", "Post-elevation Millennium enabledPlugins=" + AutoEnabledInConfig);
        } else if (hadExisting) {
          AutoEnabledInConfig = IsPluginEnabledInMillennium();
          Log("MILL_CFG", "Update preserved existing Millennium enabledPlugins=" + AutoEnabledInConfig);
        } else {
          DidUninstallThisSession = false;
          DidAutoEnableThisSession = true;
          bool cfgOk = SetPluginEnabledInMillennium(true);
          AutoEnabledInConfig = cfgOk && IsPluginEnabledInMillennium();
          Log(AutoEnabledInConfig ? "MILL_CFG" : "MILL_CFG_WARN", "Fresh install auto-enable ok=" + cfgOk + ", verified=" + AutoEnabledInConfig);
        }
        DetectSteamAndMillennium(!string.IsNullOrEmpty(CustomSelectedPath) ? CustomSelectedPath : SteamDir);
        if (string.IsNullOrEmpty(InstalledVersion)) {
          throw new Exception("ERR_MISSING_FILES");
        }
        AutoEnabledInConfig = IsPluginEnabledInMillennium();
        Log("EXTRACT_OK", "Promoted " + extractedCount + " files into " + targetPluginDir + " (elevated=" + usedElevation + ", verifiedAutoEnabled=" + AutoEnabledInConfig + ")");
        InstallPercent = 100;
        InstallStepCode = "done";
        InstallStatus = "done";
      } catch (Exception ex) {
        LastError = ex.Message;
        InstallStatus = "error";
        Log("INSTALL_ERR", ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace);
      } finally {
        if (File.Exists(tmpZip)) { try { File.Delete(tmpZip); } catch {} }
        if (!string.IsNullOrEmpty(stageDir) && Directory.Exists(stageDir)) {
          SafeCleanDirectoryContents(stageDir);
          try { Directory.Delete(stageDir, true); } catch {}
        }
        if (!string.IsNullOrEmpty(backupDir) && Directory.Exists(backupDir)) {
          SafeCleanDirectoryContents(backupDir);
          try { Directory.Delete(backupDir, true); } catch {}
        }
      }
    }

    static bool SetPluginEnabledInMillennium(bool enable) {
      try {
        string cfgPath = enable ? ResolveMillenniumConfigPathForWrite() : FindMillenniumConfigPath();
        if (string.IsNullOrEmpty(cfgPath)) return !enable;
        string cfgDir = Path.GetDirectoryName(cfgPath);
        if (HasReparsePointInChain(SteamDir) || HasReparsePointInChain(cfgPath)) {
          Log("MILL_CFG_ERR", "Blocked reparse point in Millennium config chain: " + cfgPath);
          return false;
        }
        try { if (File.Exists(cfgPath + ".repage_bak")) File.Delete(cfgPath + ".repage_bak"); } catch {}

        string tmp = cfgPath + ".repage_tmp";
        string swapBak = cfgPath + ".repage_swap_bak";
        for (int attempt = 0; attempt < 3; attempt++) {
          try {
            if (HasReparsePointInChain(cfgPath)) return false;
            bool existed = File.Exists(cfgPath);
            byte[] origBytes = null;
            string updated = null;

            if (!existed) {
              if (!enable) return true;
              if (!string.IsNullOrEmpty(cfgDir)) Directory.CreateDirectory(cfgDir);
              updated = "{\n  \"plugins\": {\n    \"enabledPlugins\": [\n      \"repage-steamgrid\"\n    ]\n  }\n}\n";
            } else {
              if (new FileInfo(cfgPath).Length > 4 * 1024 * 1024) {
                Log("MILL_CFG_ERR", "Refused oversized config.json (>4 MB)");
                return false;
              }
              origBytes = File.ReadAllBytes(cfgPath);
              string raw = new UTF8Encoding(false, false).GetString(origBytes).TrimStart('\uFEFF');
              if (string.IsNullOrWhiteSpace(raw)) {
                if (!enable) return true;
                updated = "{\n  \"plugins\": {\n    \"enabledPlugins\": [\n      \"repage-steamgrid\"\n    ]\n  }\n}\n";
              } else {
              if (!IsValidJsonObject(raw)) {
                Log("MILL_CFG_ERR", "Refused to modify malformed existing config.json");
                return false;
              }
              int rootObj = raw.IndexOf('{'), ps, pe, es = -1, ee = -1;
              bool hasPlugins = FindJsonKeyInObject(raw, rootObj, "plugins", out ps, out pe);
              bool hasEnabled = hasPlugins ? FindJsonKeyInObject(raw, ps, "enabledPlugins", out es, out ee) : FindJsonKeyInObject(raw, rootObj, "enabledPlugins", out es, out ee);
              if (hasEnabled) {
                System.Collections.Generic.List<string> items;
                if (!TryParseJsonStringArray(raw, es, ee, out items)) {
                  Log("MILL_CFG_ERR", "Refused unexpected non-string-array enabledPlugins schema");
                  return false;
                }
                bool has = items.Exists(x => string.Equals(x, "repage-steamgrid", StringComparison.OrdinalIgnoreCase));
                if (enable && has) return true;
                if (!enable && !has) return true;
                if (enable) items.Add("repage-steamgrid");
                else items.RemoveAll(x => string.Equals(x, "repage-steamgrid", StringComparison.OrdinalIgnoreCase));
                StringBuilder arr = new StringBuilder();
                if (items.Count == 0) {
                  arr.Append("[]");
                } else {
                  arr.Append("[\n");
                  for (int i = 0; i < items.Count; i++) {
                    arr.Append("      \"").Append(EscapeJson(items[i])).Append("\"");
                    if (i < items.Count - 1) arr.Append(",");
                    arr.Append("\n");
                  }
                  arr.Append("    ]");
                }
                updated = raw.Substring(0, es) + arr.ToString() + raw.Substring(ee);
              } else if (hasPlugins) {
                if (!enable) return true;
                string plugVal = raw.Substring(ps, pe - ps).Trim();
                if (!plugVal.StartsWith("{")) {
                  Log("MILL_CFG_ERR", "Refused unexpected non-object plugins schema");
                  return false;
                }
                int pOpen = raw.IndexOf('{', ps);
                if (pOpen < 0 || pOpen >= pe) return false;
                string pRest = raw.Substring(pOpen + 1, pe - (pOpen + 1)).Trim();
                string ins = pRest == "}" ? "\n    \"enabledPlugins\": [\n      \"repage-steamgrid\"\n    ]\n  " : "\n    \"enabledPlugins\": [\n      \"repage-steamgrid\"\n    ],";
                updated = raw.Substring(0, pOpen + 1) + ins + raw.Substring(pOpen + 1);
              } else {
                if (!enable) return true;
                string rRest = raw.Substring(rootObj + 1).Trim();
                if (rRest == "}") {
                  updated = "{\n  \"plugins\": {\n    \"enabledPlugins\": [\n      \"repage-steamgrid\"\n    ]\n  }\n}\n";
                } else {
                  updated = raw.Substring(0, rootObj + 1) + "\n  \"plugins\": {\n    \"enabledPlugins\": [\n      \"repage-steamgrid\"\n    ]\n  }," + raw.Substring(rootObj + 1);
                }
              }
              }
            }

            if (string.IsNullOrEmpty(updated) || !IsValidJsonObject(updated)) {
              Log("MILL_CFG_ERR", "Aborted write: generated config.json failed strict JSON validation!");
              return false;
            }
            byte[] outBytes = new UTF8Encoding(false).GetBytes(updated);
            try {
              using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) {
                fs.Write(outBytes, 0, outBytes.Length);
                fs.Flush(true);
              }
              if (!BytesEqual(File.ReadAllBytes(tmp), outBytes)) throw new IOException("tmp_readback_mismatch");
              if (existed) {
                if (!File.Exists(cfgPath) || !BytesEqual(File.ReadAllBytes(cfgPath), origBytes)) {
                  throw new IOException("concurrent_modification");
                }
                string activeSwapBak = File.Exists(swapBak) ? (cfgPath + ".repage_swap_" + attempt + ".bak") : swapBak;
                if (File.Exists(activeSwapBak)) { try { File.Delete(activeSwapBak); } catch {} }
                File.Replace(tmp, cfgPath, activeSwapBak, true);
                if (!BytesEqual(File.ReadAllBytes(cfgPath), outBytes)) {
                  bool restoredOk = false;
                  if (File.Exists(activeSwapBak)) {
                    try {
                      File.Replace(activeSwapBak, cfgPath, null, true);
                      restoredOk = BytesEqual(File.ReadAllBytes(cfgPath), origBytes);
                    } catch (Exception rstEx) {
                      Log("MILL_CFG_BAK_ERR", "Restore failed (backup preserved at " + activeSwapBak + "): " + rstEx.Message);
                    }
                  }
                  if (restoredOk) {
                    try { if (File.Exists(activeSwapBak)) File.Delete(activeSwapBak); } catch {}
                    throw new IOException("final_readback_mismatch");
                  }
                  if (File.Exists(activeSwapBak)) Log("MILL_CFG_BAK_KEPT", "Preserved recovery backup at: " + activeSwapBak);
                  return false;
                }
                try { if (File.Exists(activeSwapBak)) File.Delete(activeSwapBak); } catch {}
              } else {
                if (File.Exists(cfgPath)) throw new IOException("concurrent_creation");
                File.Move(tmp, cfgPath);
                if (!BytesEqual(File.ReadAllBytes(cfgPath), outBytes)) throw new IOException("final_readback_mismatch");
              }
            } catch (UnauthorizedAccessException) {
              try { if (File.Exists(tmp)) File.Delete(tmp); } catch {}
              if (!existed) throw;
              if (!BytesEqual(File.ReadAllBytes(cfgPath), origBytes)) throw new IOException("concurrent_modification");
              try {
                using (FileStream fs = new FileStream(cfgPath, FileMode.Open, FileAccess.Write, FileShare.None)) {
                  fs.Seek(0, SeekOrigin.Begin);
                  fs.Write(outBytes, 0, outBytes.Length);
                  fs.SetLength(outBytes.Length);
                  fs.Flush(true);
                }
                if (!BytesEqual(File.ReadAllBytes(cfgPath), outBytes)) throw new IOException("direct_readback_mismatch");
              } catch {
                if (origBytes != null) {
                  try {
                    using (FileStream rfs = new FileStream(cfgPath, FileMode.Open, FileAccess.Write, FileShare.None)) {
                      rfs.Seek(0, SeekOrigin.Begin);
                      rfs.Write(origBytes, 0, origBytes.Length);
                      rfs.SetLength(origBytes.Length);
                      rfs.Flush(true);
                    }
                  } catch (Exception rEx) {
                    Log("MILL_CFG_ROLLBACK_ERR", "Direct rollback failed: " + rEx.Message);
                  }
                }
                throw;
              }
            }
            Log("MILL_CFG", "Safely updated & verified " + cfgPath + " (enable=" + enable + ")");
            return true;
          } catch (IOException ioEx) {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch {}
            if (attempt < 2) { Thread.Sleep(120); continue; }
            Log("MILL_CFG_ERR", "Atomic write failed after retries: " + ioEx.Message);
            return false;
          }
        }
        return false;
      } catch (Exception ex) {
        Log("MILL_CFG_ERR", ex.Message);
        return false;
      }
    }

    static string QuoteWindowsArg(string arg) {
      if (arg == null) return "\"\"";
      bool needsQuotes = arg.Length == 0 || arg.IndexOfAny(new char[] { ' ', '\t', '\n', '\v', '"' }) >= 0;
      if (!needsQuotes) return arg;
      StringBuilder sb = new StringBuilder();
      sb.Append('"');
      int backslashes = 0;
      for (int i = 0; i < arg.Length; i++) {
        char c = arg[i];
        if (c == '\\') {
          backslashes++;
        } else if (c == '"') {
          sb.Append('\\', backslashes * 2 + 1);
          sb.Append('"');
          backslashes = 0;
        } else {
          if (backslashes > 0) { sb.Append('\\', backslashes); backslashes = 0; }
          sb.Append(c);
        }
      }
      if (backslashes > 0) sb.Append('\\', backslashes * 2);
      sb.Append('"');
      return sb.ToString();
    }

    static void GrantOwnerModifyPermission(string dirPath, string ownerSid) {
      try {
        if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath) || HasReparsePointInChain(dirPath)) return;
        System.Security.Principal.SecurityIdentifier sid = null;
        if (!string.IsNullOrEmpty(ownerSid) && ownerSid != "none") {
          sid = new System.Security.Principal.SecurityIdentifier(ownerSid);
        } else {
          var id = System.Security.Principal.WindowsIdentity.GetCurrent();
          if (id != null) sid = id.User;
        }
        if (sid == null) return;
        var rule = new System.Security.AccessControl.FileSystemAccessRule(
          sid,
          System.Security.AccessControl.FileSystemRights.Modify,
          System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
          System.Security.AccessControl.PropagationFlags.None,
          System.Security.AccessControl.AccessControlType.Allow
        );
        var sec = Directory.GetAccessControl(dirPath);
        sec.AddAccessRule(rule);
        Directory.SetAccessControl(dirPath, sec);
      } catch (Exception ex) {
        Log("ACL_WARN", "Could not update directory ACL on " + dirPath + ": " + ex.Message);
      }
    }

    static int RunElevatedSelf(string arguments) {
      try {
        ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, arguments);
        psi.UseShellExecute = true;
        psi.Verb = "runas";
        psi.WindowStyle = ProcessWindowStyle.Hidden;
        using (Process p = Process.Start(psi)) {
          if (p == null) return -1;
          if (!p.WaitForExit(180000)) {
            Log("UAC_TIMEOUT", "Elevated helper did not exit within 180s and may still be running");
            return -2;
          }
          return p.ExitCode;
        }
      } catch (Exception ex) {
        Log("UAC_CANCEL", ex.Message);
        return -3;
      }
    }

    static bool IsPathUnderDirectory(string filePath, string rootDir) {
      try {
        if (string.IsNullOrEmpty(filePath) || string.IsNullOrEmpty(rootDir)) return false;
        string fullFile = Path.GetFullPath(filePath);
        string fullRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return fullFile.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
      } catch { return false; }
    }

    static int ExecuteElevatedInstall(string zipPath, string shaArg, string dstTarget, string steamRoot, bool cleanFirst, string ownerSid) {
      string elevId = Guid.NewGuid().ToString("N").Substring(0, 6);
      string elevStage = Path.Combine(Path.GetTempPath(), "Repage_ElevStage_" + elevId);
      string elevBak = Path.Combine(Path.GetTempPath(), "Repage_ElevBak_" + elevId);
      try {
        if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath)) return 2;
        string fullZip = Path.GetFullPath(zipPath);
        string zipName = Path.GetFileName(fullZip);
        string callerTemp = Path.GetDirectoryName(LogFilePath) ?? "";
        bool inKnownTemp = IsPathUnderDirectory(fullZip, Path.GetTempPath()) || (!string.IsNullOrEmpty(callerTemp) && IsPathUnderDirectory(fullZip, callerTemp));
        if (!inKnownTemp || HasReparsePointInChain(fullZip) || !zipName.StartsWith("Repage_Install_", StringComparison.OrdinalIgnoreCase) || !zipName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) {
          Log("ELEVATED_ERR", "Rejected untrusted zipPath: " + fullZip);
          return 2;
        }
        string targetReason;
        if (!IsValidElevatedPluginTarget(dstTarget, steamRoot, out targetReason)) {
          Log("ELEVATED_ERR", "Rejected untrusted dstTarget (" + targetReason + "): " + (dstTarget ?? ""));
          return 2;
        }
        if (!IsValidSha256Hex(shaArg)) {
          Log("ELEVATED_ERR", "Rejected missing or invalid SHA-256 argument in elevated install.");
          return 2;
        }
        SteamDir = Path.GetFullPath(steamRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string unusedSha = "";
        ExtractAndVerifyZipToDir(fullZip, shaArg, elevStage, out unusedSha);
        bool hadExisting = Directory.Exists(dstTarget);
        if (hadExisting && CheckDirectoryLocks(dstTarget) > 0) {
          Log("ELEVATED_PRECHECK_LOCKED", "Locked files detected before clean/copy in " + dstTarget);
          return 3;
        }
        if (hadExisting) {
          try { CopyDirectoryRecursive(dstTarget, elevBak); } catch (Exception bkEx) { Log("ELEVATED_BACKUP_WARN", bkEx.Message); }
        }
        try {
          Directory.CreateDirectory(dstTarget);
          if (cleanFirst && hadExisting) {
            int lockCount = CleanDirectoryCountFailures(dstTarget);
            if (lockCount > 0) throw new IOException("ERR_INSTALL_LOCKED");
          }
          CopyDirectoryRecursive(elevStage, dstTarget);
          GrantOwnerModifyPermission(dstTarget, ownerSid);
          if (hadExisting) {
            Log("ELEVATED_MILL_CFG", "Update preserved existing Millennium enabledPlugins=" + IsPluginEnabledInMillennium());
          } else {
            bool cfgOk = SetPluginEnabledInMillennium(true);
            try { string cp = FindMillenniumConfigPath(); if (!string.IsNullOrEmpty(cp)) GrantConfigAccessLeastPrivilege(cp, ownerSid); } catch {}
            Log("ELEVATED_MILL_CFG", "Fresh install SetPluginEnabledInMillennium=" + cfgOk + ", verified=" + IsPluginEnabledInMillennium());
          }
          return 0;
        } catch (Exception applyEx) {
          Log("ELEVATED_ROLLBACK", "Elevated apply failed (" + applyEx.Message + "), rolling back...");
          RollbackPluginDirectory(dstTarget, elevBak, hadExisting);
          return IsFileLockedException(applyEx) ? 3 : 1;
        }
      } catch (Exception ex) {
        Log("ELEVATED_INSTALL_ERR", ex.Message);
        return IsFileLockedException(ex) ? 3 : 1;
      } finally {
        if (Directory.Exists(elevStage)) { SafeCleanDirectoryContents(elevStage); try { Directory.Delete(elevStage, true); } catch {} }
        if (Directory.Exists(elevBak)) { SafeCleanDirectoryContents(elevBak); try { Directory.Delete(elevBak, true); } catch {} }
      }
    }

    static int ExecuteElevatedUninstall(string steamRoot, string pluginsRoot, string ownerSid, bool cleanConfig) {
      try {
        if (string.IsNullOrEmpty(steamRoot)) return 2;
        string fullSteam = Path.GetFullPath(steamRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (HasReparsePointInChain(fullSteam) || !Directory.Exists(fullSteam) || !File.Exists(Path.Combine(fullSteam, "steam.exe"))) {
          Log("ELEVATED_UNINSTALL_ERR", "Rejected untrusted steamRoot: " + fullSteam);
          return 2;
        }
        SteamDir = fullSteam;
        var candidateBases = new System.Collections.Generic.List<string>();
        if (!string.IsNullOrEmpty(pluginsRoot)) {
          string normP = Path.GetFullPath(pluginsRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
          string uninstReason;
          if (IsValidElevatedPluginTarget(Path.Combine(normP, "repage-steamgrid"), SteamDir, out uninstReason)) {
            candidateBases.Add(normP);
          } else {
            Log("ELEVATED_UNINSTALL_ERR", "Rejected untrusted pluginsRoot (" + uninstReason + "): " + normP);
          }
        }
        string p1 = Path.GetFullPath(Path.Combine(SteamDir, "plugins")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string p2 = Path.GetFullPath(Path.Combine(SteamDir, "millennium", "plugins")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!candidateBases.Contains(p1)) candidateBases.Add(p1);
        if (!candidateBases.Contains(p2)) candidateBases.Add(p2);
        PluginsDir = candidateBases.Count > 0 ? candidateBases[0] : p2;
        foreach (string bDir in candidateBases) {
          if (HasReparsePointInChain(Path.Combine(bDir, "repage-steamgrid"))) continue;
          if (string.IsNullOrEmpty(bDir)) continue;
          string target = Path.Combine(bDir, "repage-steamgrid");
          if (Directory.Exists(target) && CheckDirectoryLocks(target) > 0) {
            Log("ELEVATED_UNINSTALL_PRECHECK_LOCKED", "Locked files in " + target);
            return 3;
          }
        }
        if (cleanConfig) {
          bool elCleanOk = SetPluginEnabledInMillennium(false);
          bool elStill = IsPluginEnabledInMillennium();
          Log((elCleanOk && !elStill) ? "ELEVATED_MILL_CFG" : "ELEVATED_MILL_CFG_WARN", "Uninstall Millennium config clean ok=" + elCleanOk + ", stillEnabled=" + elStill);
          try { string cp = FindMillenniumConfigPath(); if (!string.IsNullOrEmpty(cp)) GrantConfigAccessLeastPrivilege(cp, ownerSid); } catch {}
        }
        foreach (string bDir in candidateBases) {
          if (string.IsNullOrEmpty(bDir) || HasReparsePointInChain(Path.Combine(bDir, "repage-steamgrid"))) continue;
          string target = Path.Combine(bDir, "repage-steamgrid");
          if (Directory.Exists(target)) {
            int lockCount = CleanDirectoryCountFailures(target);
            try { Directory.Delete(target, true); } catch {}
            if (lockCount > 0 || Directory.Exists(target)) {
              Log("ELEVATED_UNINSTALL_LOCKED", "Remaining locked files in " + target);
              return 3;
            }
          }
        }
        return 0;
      } catch (Exception ex) {
        Log("ELEVATED_UNINSTALL_ERR", ex.Message);
        return IsFileLockedException(ex) ? 3 : 1;
      }
    }

    static string UninstallPlugin(bool cleanConfig) {
      string refreshTarget = !string.IsNullOrEmpty(CustomSelectedPath) ? CustomSelectedPath : SteamDir;
      try {
        var candidateBases = new System.Collections.Generic.List<string>();
        if (!string.IsNullOrEmpty(PluginsDir)) candidateBases.Add(PluginsDir);
        if (!string.IsNullOrEmpty(SteamDir)) {
          string p1 = Path.Combine(SteamDir, "plugins");
          string p2 = Path.Combine(SteamDir, "millennium", "plugins");
          if (!candidateBases.Contains(p1)) candidateBases.Add(p1);
          if (!candidateBases.Contains(p2)) candidateBases.Add(p2);
        }
        bool needsElevation = false;
        foreach (string bDir in candidateBases) {
          if (string.IsNullOrEmpty(bDir)) continue;
          string target = Path.Combine(bDir, "repage-steamgrid");
          if (Directory.Exists(target) && string.Equals(Path.GetFileName(target), "repage-steamgrid", StringComparison.OrdinalIgnoreCase)) {
            if (HasReparsePointInChain(target)) {
              Log("UNINSTALL_BLOCKED", "Blocked reparse point in uninstall target: " + target);
              DetectSteamAndMillennium(refreshTarget);
              return "ERR_UNTRUSTED_TARGET";
            }
            if (!CanWriteToDirectory(bDir) || !CanWriteToDirectory(target)) {
              needsElevation = true;
            } else if (CheckDirectoryLocks(target) > 0) {
              DetectSteamAndMillennium(refreshTarget);
              return "ERR_UNINSTALL_LOCKED";
            }
          }
        }
        bool directCfgOk = true;
        if (!needsElevation && cleanConfig) directCfgOk = SetPluginEnabledInMillennium(false);
        foreach (string bDir in candidateBases) {
          if (string.IsNullOrEmpty(bDir)) continue;
          string target = Path.Combine(bDir, "repage-steamgrid");
          if (Directory.Exists(target) && string.Equals(Path.GetFileName(target), "repage-steamgrid", StringComparison.OrdinalIgnoreCase)) {
            if (HasReparsePointInChain(target)) {
              Log("UNINSTALL_BLOCKED", "Blocked reparse point in uninstall target: " + target);
              DetectSteamAndMillennium(refreshTarget);
              return "ERR_UNTRUSTED_TARGET";
            }
            Log("UNINSTALL", "Removing " + target);
            if (!CanWriteToDirectory(bDir) || !CanWriteToDirectory(target)) {
              needsElevation = true;
              continue;
            }
            try {
              int lockCount = CleanDirectoryCountFailures(target);
              if (lockCount > 0) {
                DetectSteamAndMillennium(refreshTarget);
                return "ERR_UNINSTALL_LOCKED";
              }
              Directory.Delete(target, true);
            } catch (UnauthorizedAccessException) {
              needsElevation = true;
            } catch (Exception delEx) {
              Log("UNINSTALL_DEL_WARN", delEx.Message);
              if (IsFileLockedException(delEx)) {
                DetectSteamAndMillennium(refreshTarget);
                return "ERR_UNINSTALL_LOCKED";
              }
            }
          }
        }
        if (needsElevation) {
          string uSid = "none";
          try { var id = System.Security.Principal.WindowsIdentity.GetCurrent(); if (id != null && id.User != null) uSid = id.User.Value; } catch {}
          Log("UNINSTALL_UAC", "Requesting UAC elevation for uninstall (cleanConfig=" + cleanConfig + ")...");
          string uArgs = "--elevated-uninstall " + QuoteWindowsArg(SteamDir) + " " + QuoteWindowsArg(PluginsDir) + " " + QuoteWindowsArg(uSid) + " " + (cleanConfig ? "1" : "0") + " " + QuoteWindowsArg(LogFilePath);
          int code = RunElevatedSelf(uArgs);
          if (code == -3) {
            DetectSteamAndMillennium(refreshTarget);
            return "ERR_ELEVATION_CANCELLED";
          }
          if (code == 3) {
            DetectSteamAndMillennium(refreshTarget);
            return "ERR_UNINSTALL_LOCKED";
          }
          if (code != 0) {
            DetectSteamAndMillennium(refreshTarget);
            return "ERR_UNINSTALL_FAILED";
          }
        }
        foreach (string bDir in candidateBases) {
          if (string.IsNullOrEmpty(bDir)) continue;
          string target = Path.Combine(bDir, "repage-steamgrid");
          if (Directory.Exists(target)) {
            DetectSteamAndMillennium(refreshTarget);
            return "ERR_UNINSTALL_LOCKED";
          }
        }
        if (cleanConfig) {
          bool finalCfgOk = needsElevation ? SetPluginEnabledInMillennium(false) : (directCfgOk && !IsPluginEnabledInMillennium());
          bool stillEnabled = IsPluginEnabledInMillennium();
          ConfigCleanPending = !finalCfgOk || stillEnabled;
          DidUninstallThisSession = true;
        } else {
          ConfigCleanPending = false;
          DidUninstallThisSession = false;
        }
        DidAutoEnableThisSession = false;
        DetectSteamAndMillennium(refreshTarget);
        InstalledVersion = "";
        Log(ConfigCleanPending ? "UNINSTALL_CFG_PENDING" : "UNINSTALL_OK", cleanConfig ? (ConfigCleanPending ? "Plugin files removed, but Millennium config.json still lists repage-steamgrid" : "Removed repage-steamgrid and cleaned Millennium config") : "Removed repage-steamgrid files (kept user config & Millennium state)");
        return "";
      } catch (Exception ex) {
        Log("UNINSTALL_ERR", ex.Message);
        DetectSteamAndMillennium(refreshTarget);
        return ex.Message;
      }
    }

    static void SendJson(HttpListenerResponse res, string json) {
      byte[] b = Encoding.UTF8.GetBytes(json);
      res.Headers["Cache-Control"] = "no-store";
      res.ContentType = "application/json; charset=utf-8";
      res.ContentLength64 = b.Length;
      res.OutputStream.Write(b, 0, b.Length);
      res.Close();
    }

    static string BuildStatusJson(bool picked) {
      lock (StateLock) {
        string shownPath = !string.IsNullOrEmpty(PluginsDir) ? PluginsDir : SteamDir;
        return "{" +
          "\"picked\":" + (picked ? "true" : "false") + "," +
          "\"osLocale\":\"" + EscapeJson(OsLocale) + "\"," +
          "\"online\":" + (IsOnline ? "true" : "false") + "," +
          "\"shaAvailable\":" + (IsValidSha256Hex(ExpectedZipSha256) ? "true" : "false") + "," +
          "\"steamRunning\":" + (IsSteamOrHelperRunning() ? "true" : "false") + "," +
          "\"autoEnabled\":" + (AutoEnabledInConfig ? "true" : "false") + "," +
          "\"configCleanPending\":" + (ConfigCleanPending ? "true" : "false") + "," +
          "\"devTest\":" + (IsDevTestBuild() ? "true" : "false") + "," +
          "\"customFolder\":" + (!string.IsNullOrEmpty(CustomSelectedPath) ? "true" : "false") + "," +
          "\"steamPath\":\"" + EscapeJson(shownPath) + "\"," +
          "\"hasMillennium\":" + (HasMillennium ? "true" : "false") + "," +
          "\"installedVersion\":\"" + EscapeJson(InstalledVersion) + "\"," +
          "\"latestVersion\":\"" + EscapeJson(LatestVersion) + "\"," +
          "\"error\":\"" + EscapeJson(LastError) + "\"" +
        "}";
      }
    }

    static bool IsDevTestBuild() {
#if DEV_TEST
      return true;
#else
      return false;
#endif
    }

    static string RunDevSelfTestSuite() {
#if !DEV_TEST
      return "{\"ok\":false,\"passed\":0,\"total\":0,\"log\":\"DEV_TEST disabled\"}";
#else
      StringBuilder tlog = new StringBuilder();
      int passed = 0, total = 0;
      string origSteam = SteamDir, origPlugins = PluginsDir, origCustom = CustomSelectedPath, origVer = InstalledVersion;
      bool origAuto = AutoEnabledInConfig, origDidAuto = DidAutoEnableThisSession, origDidUn = DidUninstallThisSession, origPend = ConfigCleanPending;
      bool origHasMill = HasMillennium;
      string tx = Guid.NewGuid().ToString("N").Substring(0, 8);
      string sbx = Path.Combine(Path.GetTempPath(), "Repage_SelfTest_" + tx);
      string realCfg = FindMillenniumConfigPath();
      byte[] realCfgBackupBytes = null;
      string realCfgOrigSha = "";
      string realCfgTempBak = Path.Combine(Path.GetTempPath(), "Repage_DevTest_RealCfg_" + tx + ".bak");

      Action<string> TLog = (m) => { tlog.AppendLine("[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + m); };
      Func<string, Func<bool, string>, bool> RunCase = (name, body) => {
        total++;
        try {
          string detail = body(true);
          passed++;
          TLog("[PASS] " + name + (string.IsNullOrEmpty(detail) ? "" : (" -> " + detail)));
          return true;
        } catch (Exception ex) {
          TLog("[FAIL] " + name + " -> " + ex.Message);
          return false;
        }
      };

      try {
        TLog("=== REPAGE SETUP DEV AUTO-TEST SUITE (tx=" + tx + ") ===");
        TLog("Ambiente inicial: SteamDir=" + origSteam + " | PluginsDir=" + origPlugins + " | InstalledVer=" + origVer + " | SteamRunning=" + IsSteamRunning());
        if (!string.IsNullOrEmpty(realCfg) && File.Exists(realCfg)) {
          realCfgBackupBytes = File.ReadAllBytes(realCfg);
          realCfgOrigSha = ComputeFileSha256(realCfg);
          File.WriteAllBytes(realCfgTempBak, realCfgBackupBytes);
          TLog("[BACKUP] config.json real salvo em memoria + " + realCfgTempBak + " (" + realCfgBackupBytes.Length + " bytes, SHA-256=" + realCfgOrigSha + ")");
        } else {
          TLog("[BACKUP] Nenhum config.json real existente no momento.");
        }

        Directory.CreateDirectory(sbx);
        string fakeZip = Path.Combine(sbx, "test_pkg.zip");
        using (FileStream zfs = new FileStream(fakeZip, FileMode.Create, FileAccess.Write))
        using (ZipArchive za = new ZipArchive(zfs, ZipArchiveMode.Create)) {
          var pj = za.CreateEntry("repage-steamgrid/plugin.json");
          using (var sw = new StreamWriter(pj.Open(), new UTF8Encoding(false))) sw.Write("{\"name\":\"repage-steamgrid\",\"version\":\"6.2.3\"}");
          var mj = za.CreateEntry("repage-steamgrid/metadata.json");
          using (var sw = new StreamWriter(mj.Open(), new UTF8Encoding(false))) sw.Write("{\"version\":\"6.2.3\"}");
          var ml = za.CreateEntry("repage-steamgrid/backend/main.lua");
          using (var sw = new StreamWriter(ml.Open(), new UTF8Encoding(false))) sw.Write("return {}");
          var il = za.CreateEntry("repage-steamgrid/backend/icons.lua");
          using (var sw = new StreamWriter(il.Open(), new UTF8Encoding(false))) sw.Write("return {}");
          var dx = za.CreateEntry("repage-steamgrid/.millennium/dist/index.js");
          byte[] rndBuf = new byte[12000]; new Random(42).NextBytes(rndBuf);
          using (var sw = new StreamWriter(dx.Open(), new UTF8Encoding(false))) sw.Write("/* test " + Convert.ToBase64String(rndBuf) + " */");
        }
        string fakeZipSha = ComputeFileSha256(fakeZip);
        TLog("[PREP] Pacote ZIP de teste criado (SHA-256=" + fakeZipSha + ")");

        RunCase("T01 Pasta SEM Millennium (steam.exe apenas)", (_) => {
          string noMill = Path.Combine(sbx, "Steam_NoMill");
          Directory.CreateDirectory(noMill);
          File.WriteAllText(Path.Combine(noMill, "steam.exe"), "MZ");
          DetectSteamAndMillennium(noMill);
          if (HasMillennium) throw new Exception("Detectou Millennium indevidamente em pasta vazia!");
          return "HasMillennium=False confirmado";
        });

        string vRoot = Path.Combine(sbx, "Steam_Virgin");
        string vPlug = Path.Combine(vRoot, "millennium", "plugins");
        string vTarget = Path.Combine(vPlug, "repage-steamgrid");
        string vCfg = Path.Combine(vRoot, "millennium", "config", "config.json");

        RunCase("T02 Instalacao limpa em Millennium VIRGEM (sem config.json)", (_) => {
          Directory.CreateDirectory(vPlug);
          File.WriteAllText(Path.Combine(vRoot, "steam.exe"), "MZ");
          File.WriteAllText(Path.Combine(vRoot, "millennium", "millennium.dll"), "MZ");
          DetectSteamAndMillennium(vRoot);
          if (!HasMillennium || !string.IsNullOrEmpty(InstalledVersion)) throw new Exception("Deteccao inicial incorreta: hasMill=" + HasMillennium + ", ver=" + InstalledVersion);
          string stg = Path.Combine(sbx, "stg1"); string outSha;
          int cnt = ExtractAndVerifyZipToDir(fakeZip, fakeZipSha, stg, out outSha);
          Directory.CreateDirectory(vTarget);
          CopyDirectoryRecursive(stg, vTarget);
          bool enOk = SetPluginEnabledInMillennium(true);
          bool verOk = IsPluginEnabledInMillennium();
          if (!enOk || !verOk || !File.Exists(vCfg)) throw new Exception("Falhou ao criar/ativar config.json virgem: enOk=" + enOk + ", verOk=" + verOk);
          byte[] rawB = File.ReadAllBytes(vCfg);
          if (rawB.Length >= 3 && rawB[0] == 0xEF && rawB[1] == 0xBB && rawB[2] == 0xBF) throw new Exception("config.json gravado com BOM!");
          DetectSteamAndMillennium(vRoot);
          if (InstalledVersion != "6.2.3") throw new Exception("InstalledVersion esperada 6.2.3, obteve " + InstalledVersion);
          return "Arquivos=" + cnt + ", config.json criado sem BOM, autoEnabled=True, ver=6.2.3";
        });

        RunCase("T03 config.json existente SEM chave 'plugins' (preservando general/themes)", (_) => {
          string noPlugJson = "{\n  \"general\": { \"injectCSS\": true },\n  \"themes\": { \"activeTheme\": \"Aika\" }\n}\n";
          File.WriteAllText(vCfg, noPlugJson, new UTF8Encoding(false));
          if (!SetPluginEnabledInMillennium(true) || !IsPluginEnabledInMillennium()) throw new Exception("Nao injetou plugins.enabledPlugins!");
          string after = File.ReadAllText(vCfg, Encoding.UTF8);
          if (!IsValidJsonObject(after) || !after.Contains("\"Aika\"") || !after.Contains("\"injectCSS\"")) throw new Exception("Perdeu chaves existentes!");
          return "Injetado preservando general/themes intactos";
        });

        RunCase("T04 config.json multi-plugin (steam-librarian) + escape Unicode \\u002d", (_) => {
          string mpJson = "{\n  \"plugins\": {\n    \"enabledPlugins\": [\n      \"steam-librarian\"\n    ]\n  }\n}\n";
          File.WriteAllText(vCfg, mpJson, new UTF8Encoding(false));
          if (!SetPluginEnabledInMillennium(true) || !IsPluginEnabledInMillennium()) throw new Exception("Falhou ao adicionar em multi-plugin!");
          string after = File.ReadAllText(vCfg, Encoding.UTF8);
          if (!after.Contains("steam-librarian") || !after.Contains("repage-steamgrid")) throw new Exception("Lista incompleta: " + after);
          string escJson = "{\n  \"plugins\": {\n    \"enabledPlugins\": [\n      \"repage\\u002dsteamgrid\"\n    ]\n  }\n}\n";
          File.WriteAllText(vCfg, escJson, new UTF8Encoding(false));
          if (!IsPluginEnabledInMillennium()) throw new Exception("Nao reconheceu escape \\u002d!");
          File.WriteAllText(vCfg, after, new UTF8Encoding(false));
          return "Multi-plugin preservado + escape Unicode validado";
        });

        RunCase("T05 Protecao anti-corrupcao em schema inesperado e JSON quebrado", (_) => {
          string badSchema = "{\n  \"plugins\": {\n    \"enabledPlugins\": [123, null]\n  }\n}\n";
          File.WriteAllText(vCfg, badSchema, new UTF8Encoding(false));
          string h1 = ComputeFileSha256(vCfg);
          if (SetPluginEnabledInMillennium(true)) throw new Exception("Deveria recusar array misto [123, null]!");
          if (ComputeFileSha256(vCfg) != h1) throw new Exception("Alterou arquivo com schema inesperado!");
          string broken = "{ broken json ";
          File.WriteAllText(vCfg, broken, new UTF8Encoding(false));
          string h2 = ComputeFileSha256(vCfg);
          if (SetPluginEnabledInMillennium(true)) throw new Exception("Deveria recusar JSON quebrado!");
          if (ComputeFileSha256(vCfg) != h2) throw new Exception("Alterou JSON quebrado!");
          return "Recusou ambos sem tocar nos bytes";
        });

        RunCase("T06 Desinstalacao padrao (cleanConfig=false preserva config.json)", (_) => {
          string mpJson = "{\n  \"plugins\": {\n    \"enabledPlugins\": [\n      \"steam-librarian\",\n      \"repage-steamgrid\"\n    ]\n  }\n}\n";
          File.WriteAllText(vCfg, mpJson, new UTF8Encoding(false));
          DetectSteamAndMillennium(vRoot);
          string uErr = UninstallPlugin(false);
          if (!string.IsNullOrEmpty(uErr) || Directory.Exists(vTarget)) throw new Exception("Falhou ao remover pasta: " + uErr);
          if (!IsPluginEnabledInMillennium() || ConfigCleanPending) throw new Exception("Deveria manter entrada na config quando cleanConfig=false!");
          return "Pasta removida e config preservada para retorno";
        });

        RunCase("T07 Reinstalacao + Desinstalacao limpa (cleanConfig=true)", (_) => {
          Directory.CreateDirectory(vTarget);
          CopyDirectoryRecursive(Path.Combine(sbx, "stg1"), vTarget);
          DetectSteamAndMillennium(vRoot);
          string uErr = UninstallPlugin(true);
          if (!string.IsNullOrEmpty(uErr) || Directory.Exists(vTarget)) throw new Exception("Falhou ao remover pasta: " + uErr);
          if (IsPluginEnabledInMillennium() || ConfigCleanPending) throw new Exception("Entrada ainda ficou na config!");
          string after = File.ReadAllText(vCfg, Encoding.UTF8);
          if (!after.Contains("steam-librarian")) throw new Exception("Apagou steam-librarian por engano!");
          return "Pasta removida + repage-steamgrid removido + steam-librarian intacto";
        });

        RunCase("T08 Bloqueios de seguranca (destinos elevados, URLs, SHA-256)", (_) => {
          string r;
          if (IsValidElevatedPluginTarget("C:\\Windows\\System32\\repage-steamgrid", vRoot, out r)) throw new Exception("Aceitou System32!");
          if (IsValidElevatedPluginTarget(Path.Combine(vPlug, "outro-plugin"), vRoot, out r)) throw new Exception("Aceitou outra pasta!");
          if (!IsValidElevatedPluginTarget(vTarget, vRoot, out r)) throw new Exception("Rejeitou destino valido: " + r);
          if (IsAllowedGithubDownloadUrl("https://evil.com/x.zip", true)) throw new Exception("Aceitou URL maliciosa!");
          if (!IsAllowedGithubDownloadUrl("https://github.com/Klastein/Repage-SteamGrid/releases/download/v6.2.3/Repage_SteamGrid_6.2.3.zip", false)) throw new Exception("Rejeitou URL oficial!");
          bool missCaught = false;
          try { string s2; ExtractAndVerifyZipToDir(fakeZip, "", Path.Combine(sbx, "stg_bad"), out s2); } catch (Exception ex) { if (ex.Message.Contains("ERR_SHA256_MISSING")) missCaught = true; }
          if (!missCaught) throw new Exception("Nao bloqueou SHA-256 ausente!");
          return "Todos os guards ativos";
        });

        RunCase("T09 Remocao do config.json e recriacao automatica + re-verificacao", (_) => {
          DetectSteamAndMillennium(vRoot);
          if (File.Exists(vCfg)) File.Delete(vCfg);
          if (IsPluginEnabledInMillennium()) throw new Exception("Reportou ativo sem config.json!");
          Directory.CreateDirectory(vTarget);
          CopyDirectoryRecursive(Path.Combine(sbx, "stg1"), vTarget);
          DetectSteamAndMillennium(vRoot);
          if (!SetPluginEnabledInMillennium(true) || !IsPluginEnabledInMillennium()) throw new Exception("Nao recriou config.json ausente!");
          return "Recriado e verificado ativo mesmo sem arquivo previo";
        });

        RunCase("T10 Teste com backup e restauracao SHA-256 do config.json REAL do PC", (_) => {
          SteamDir = origSteam; PluginsDir = origPlugins; CustomSelectedPath = origCustom;
          string curReal = FindMillenniumConfigPath();
          if (string.IsNullOrEmpty(curReal) || !File.Exists(curReal)) return "SKIP_REAL (sem config.json real instalado)";
          if (!IsValidJsonObject(File.ReadAllText(curReal, Encoding.UTF8).TrimStart('\uFEFF'))) throw new Exception("config.json real invalido!");
          bool wasEn = IsPluginEnabledInMillennium();
          if (CanWriteToDirectory(Path.GetDirectoryName(curReal))) {
            bool opOk = SetPluginEnabledInMillennium(!wasEn);
            TLog("  [T10] Alternancia temporaria no config real ok=" + opOk + " -> restaurando original...");
            File.WriteAllBytes(curReal, realCfgBackupBytes);
          }
          string afterSha = ComputeFileSha256(curReal);
          if (afterSha != realCfgOrigSha) throw new Exception("SHA-256 pos-restauracao divergiu! esperado=" + realCfgOrigSha + " atual=" + afterSha);
          return "Leitura/alternancia/restauracao real 100% identica (SHA-256=" + afterSha + ", ativo=" + wasEn + ")";
        });

        RunCase("T11 Millennium v2 legado (Steam\\ext\\config.json + Steam\\plugins)", (_) => {
          string v2Root = Path.Combine(sbx, "Steam_MillV2");
          string v2Ext = Path.Combine(v2Root, "ext");
          string v2Plug = Path.Combine(v2Root, "plugins");
          string v2Cfg = Path.Combine(v2Ext, "config.json");
          string v2Target = Path.Combine(v2Plug, "repage-steamgrid");
          Directory.CreateDirectory(v2Ext);
          Directory.CreateDirectory(v2Plug);
          File.WriteAllText(Path.Combine(v2Root, "steam.exe"), "MZ");
          File.WriteAllText(Path.Combine(v2Ext, "millennium.dll"), "MZ");
          DetectSteamAndMillennium(v2Root);
          if (!HasMillennium || !string.Equals(PluginsDir, v2Plug, StringComparison.OrdinalIgnoreCase)) throw new Exception("Deteccao v2 falhou: hasMill=" + HasMillennium + ", plugins=" + PluginsDir);
          Directory.CreateDirectory(v2Target);
          CopyDirectoryRecursive(Path.Combine(sbx, "stg1"), v2Target);
          if (!SetPluginEnabledInMillennium(true) || !File.Exists(v2Cfg) || !IsPluginEnabledInMillennium()) throw new Exception("Falhou criar/ativar ext\\config.json!");
          string uErr = UninstallPlugin(true);
          if (!string.IsNullOrEmpty(uErr) || Directory.Exists(v2Target) || IsPluginEnabledInMillennium()) throw new Exception("Falhou desinstalacao limpa v2: " + uErr);
          return "v2 detectado, ext\\config.json criado/ativado e limpo";
        });

        RunCase("T12 Junction NTFS real (mklink /J) no meio do caminho bloqueada", (_) => {
          string jSteam = Path.Combine(sbx, "Steam_Junc");
          string jExtTarget = Path.Combine(sbx, "External_Outside");
          string jLink = Path.Combine(jSteam, "millennium");
          Directory.CreateDirectory(jSteam);
          Directory.CreateDirectory(Path.Combine(jExtTarget, "plugins", "repage-steamgrid"));
          Directory.CreateDirectory(Path.Combine(jExtTarget, "config"));
          File.WriteAllText(Path.Combine(jSteam, "steam.exe"), "MZ");
          File.WriteAllText(Path.Combine(jExtTarget, "config", "config.json"), "{\"plugins\":{\"enabledPlugins\":[]}}", new UTF8Encoding(false));
          var psi = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + jLink + "\" \"" + jExtTarget + "\"");
          psi.CreateNoWindow = true; psi.UseShellExecute = false;
          using (var p = Process.Start(psi)) { p.WaitForExit(4000); }
          try {
            if (!Directory.Exists(jLink) || !IsReparsePoint(jLink)) throw new Exception("Nao foi possivel criar junction NTFS de teste");
            string deepTarget = Path.Combine(jLink, "plugins", "repage-steamgrid");
            string deepCfg = Path.Combine(jLink, "config", "config.json");
            if (!HasReparsePointInChain(deepTarget) || !HasReparsePointInChain(deepCfg)) throw new Exception("HasReparsePointInChain nao detectou junction ancestral!");
            string reason;
            if (IsValidElevatedPluginTarget(deepTarget, jSteam, out reason)) throw new Exception("IsValidElevatedPluginTarget permitiu junction ancestral!");
            SteamDir = jSteam; PluginsDir = Path.Combine(jLink, "plugins");
            if (SetPluginEnabledInMillennium(true)) throw new Exception("SetPluginEnabledInMillennium escreveu atraves de junction!");
            return "Junction real bloqueada em toda cadeia (reason=" + reason + ")";
          } finally {
            try { if (Directory.Exists(jLink)) Directory.Delete(jLink, false); } catch {}
          }
        });

        RunCase("T13 Arquivo travado em uso (FileShare.None) retorna ERR_UNINSTALL_LOCKED sem corromper", (_) => {
          Directory.CreateDirectory(vTarget);
          CopyDirectoryRecursive(Path.Combine(sbx, "stg1"), vTarget);
          DetectSteamAndMillennium(vRoot);
          string lockFile = Path.Combine(vTarget, "backend", "main.lua");
          using (FileStream lfs = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
            string err = UninstallPlugin(false);
            if (err != "ERR_UNINSTALL_LOCKED") throw new Exception("Esperava ERR_UNINSTALL_LOCKED, obteve: " + err);
            if (!File.Exists(Path.Combine(vTarget, "plugin.json"))) throw new Exception("Apagou arquivos parcialmente mesmo travado!");
          }
          return "Lock detectado previamente e pasta preservada intacta";
        });

        RunCase("T14 ZIPs hostis (SHA divergente, ZipSlip ../../evil.txt e payload.exe fora da allowlist)", (_) => {
          bool shaCaught = false;
          try { string s0; ExtractAndVerifyZipToDir(fakeZip, new string('0', 64), Path.Combine(sbx, "stg_s0"), out s0); } catch (Exception ex) { if (ex.Message.Contains("ERR_SHA256_MISMATCH")) shaCaught = true; }
          if (!shaCaught) throw new Exception("Nao bloqueou SHA-256 divergente!");
          string slipZip = Path.Combine(sbx, "zipslip.zip");
          using (FileStream zfs = new FileStream(slipZip, FileMode.Create, FileAccess.Write))
          using (ZipArchive za = new ZipArchive(zfs, ZipArchiveMode.Create)) {
            byte[] rb = new byte[6000]; new Random(7).NextBytes(rb);
            using (var sw = new StreamWriter(za.CreateEntry("repage-steamgrid/../../evil.txt").Open(), new UTF8Encoding(false))) sw.Write(Convert.ToBase64String(rb));
          }
          bool slipCaught = false;
          try { string s1; ExtractAndVerifyZipToDir(slipZip, ComputeFileSha256(slipZip), Path.Combine(sbx, "stg_s1"), out s1); } catch (Exception ex) { if (ex.Message.Contains("ERR_INVALID_ZIP")) slipCaught = true; }
          if (!slipCaught || File.Exists(Path.Combine(sbx, "evil.txt"))) throw new Exception("Falhou bloquear ZipSlip!");
          string exeZip = Path.Combine(sbx, "badexe.zip");
          using (FileStream zfs = new FileStream(exeZip, FileMode.Create, FileAccess.Write))
          using (ZipArchive za = new ZipArchive(zfs, ZipArchiveMode.Create)) {
            byte[] rb = new byte[6000]; new Random(9).NextBytes(rb);
            using (var sw = new StreamWriter(za.CreateEntry("repage-steamgrid/payload.exe").Open(), new UTF8Encoding(false))) sw.Write(Convert.ToBase64String(rb));
          }
          bool exeCaught = false;
          try { string s2; ExtractAndVerifyZipToDir(exeZip, ComputeFileSha256(exeZip), Path.Combine(sbx, "stg_s2"), out s2); } catch (Exception ex) { if (ex.Message.Contains("ERR_INVALID_ZIP")) exeCaught = true; }
          if (!exeCaught) throw new Exception("Nao bloqueou payload.exe fora da allowlist!");
          return "SHA divergente, ZipSlip e payload.exe bloqueados";
        });

        RunCase("T15 Casos extremos de JSON ({}, plugins vazio {}, plugins null)", (_) => {
          DetectSteamAndMillennium(vRoot);
          File.WriteAllText(vCfg, "{}", new UTF8Encoding(false));
          if (!SetPluginEnabledInMillennium(true) || !IsPluginEnabledInMillennium() || !IsValidJsonObject(File.ReadAllText(vCfg, Encoding.UTF8))) throw new Exception("Falhou em {} vazio!");
          File.WriteAllText(vCfg, "{\n  \"plugins\": {}\n}\n", new UTF8Encoding(false));
          if (!SetPluginEnabledInMillennium(true) || !IsPluginEnabledInMillennium() || !IsValidJsonObject(File.ReadAllText(vCfg, Encoding.UTF8))) throw new Exception("Falhou em plugins vazio {}!");
          File.WriteAllText(vCfg, "{\n  \"plugins\": null\n}\n", new UTF8Encoding(false));
          string hNull = ComputeFileSha256(vCfg);
          if (SetPluginEnabledInMillennium(true)) throw new Exception("Deveria recusar plugins: null!");
          if (ComputeFileSha256(vCfg) != hNull) throw new Exception("Alterou arquivo com plugins: null!");
          return "{} e plugins:{} ativados com JSON valido; plugins:null recusado intacto";
        });

        RunCase("T16 Allowlist completa de release (11 arquivos) + bloqueio de .bat/.ps1/ADS", (_) => {
          string fullZip = Path.Combine(sbx, "full_pkg.zip");
          using (FileStream zfs = new FileStream(fullZip, FileMode.Create, FileAccess.Write))
          using (ZipArchive za = new ZipArchive(zfs, ZipArchiveMode.Create)) {
            string[] okPaths = new string[] {
              "repage-steamgrid/plugin.json",
              "repage-steamgrid/metadata.json",
              "repage-steamgrid/README.md",
              "repage-steamgrid/.gitignore",
              "repage-steamgrid/CREDITS.md",
              "repage-steamgrid/INSTALLATION.txt",
              "repage-steamgrid/linux-fix.sh",
              "repage-steamgrid/LICENSE",
              "repage-steamgrid/backend/icons.lua",
              "repage-steamgrid/backend/main.lua",
              "repage-steamgrid/.millennium/dist/index.js"
            };
            foreach (string p in okPaths) {
              using (var sw = new StreamWriter(za.CreateEntry(p).Open(), new UTF8Encoding(false))) {
                if (p.EndsWith("plugin.json")) sw.Write("{\"name\":\"repage-steamgrid\",\"version\":\"6.5.0\"}");
                else if (p.EndsWith("index.js")) sw.Write(new string('x', 2000));
                else sw.Write("ok");
              }
            }
          }
          string fullSha = ComputeFileSha256(fullZip);
          string stgFull = Path.Combine(sbx, "stg_full");
          string outSha;
          int cnt = ExtractAndVerifyZipToDir(fullZip, fullSha, stgFull, out outSha);
          if (cnt != 11) throw new Exception("Esperava 11 arquivos extraidos, obteve " + cnt);
          foreach (string badName in new string[] { "repage-steamgrid/run.bat", "repage-steamgrid/script.ps1", "repage-steamgrid/readme.txt:hidden" }) {
            string bZip = Path.Combine(sbx, "bad_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".zip");
            using (FileStream zfs = new FileStream(bZip, FileMode.Create, FileAccess.Write))
            using (ZipArchive za = new ZipArchive(zfs, ZipArchiveMode.Create)) {
              using (var sw = new StreamWriter(za.CreateEntry(badName).Open(), new UTF8Encoding(false))) sw.Write(new string('a', 1500));
            }
            bool blocked = false;
            try { string sTmp; ExtractAndVerifyZipToDir(bZip, ComputeFileSha256(bZip), Path.Combine(sbx, "stg_b_" + Guid.NewGuid().ToString("N").Substring(0, 4)), out sTmp); }
            catch (Exception ex) { if (ex.Message.Contains("ERR_INVALID_ZIP")) blocked = true; }
            if (!blocked) throw new Exception("Nao bloqueou entrada perigosa: " + badName);
          }
          return "11 arquivos oficiais aceitos; .bat, .ps1 e ADS bloqueados";
        });

        RunCase("T17 Isolamento exato de digest SHA-256 entre assets adjacentes", (_) => {
          string zipUrl = "https://github.com/Klastein/Repage-SteamGrid/releases/download/v6.5.0/Repage_SteamGrid_6.5.0.zip";
          string exeUrl = "https://github.com/Klastein/Repage-SteamGrid/releases/download/v6.5.0/Repage_SteamGrid_Setup.exe";
          string zipSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
          string exeSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
          string mockApi = "{\"tag_name\":\"v6.5.0\",\"assets\":[" +
            "{\"name\":\"Repage_SteamGrid_Setup.exe\",\"digest\":\"sha256:" + exeSha + "\",\"browser_download_url\":\"" + exeUrl + "\"}," +
            "{\"name\":\"Repage_SteamGrid_6.5.0.zip\",\"digest\":\"sha256:" + zipSha + "\",\"browser_download_url\":\"" + zipUrl + "\"}" +
            "]}";
          string gotZip = ExtractDigestForUrl(mockApi, zipUrl);
          string gotExe = ExtractDigestForUrl(mockApi, exeUrl);
          if (gotZip != zipSha || gotExe != exeSha) throw new Exception("Digest errado! zip=" + gotZip + " exe=" + gotExe);
          return "Digest isolado exatamente por objeto JSON do asset";
        });

        RunCase("T18 Escape Win32 QuoteWindowsArg (espacos, aspas e barra invertida final)", (_) => {
          string q1 = QuoteWindowsArg("C:\\Program Files (x86)\\Steam\\millennium\\plugins");
          string q2 = QuoteWindowsArg("C:\\Temp\\dir with spaces\\");
          string q3 = QuoteWindowsArg("a\"b\\");
          if (q1 != "\"C:\\Program Files (x86)\\Steam\\millennium\\plugins\"") throw new Exception("q1 invalido: " + q1);
          if (q2 != "\"C:\\Temp\\dir with spaces\\\\\"") throw new Exception("q2 invalido: " + q2);
          if (q3 != "\"a\\\"b\\\\\"") throw new Exception("q3 invalido: " + q3);
          return "Argumentos UAC escapados corretamente";
        });

        RunCase("T19 Rollback limpo (instalacao limpa parcial removida + update restaura versao anterior)", (_) => {
          string rbFresh = Path.Combine(sbx, "rb_fresh");
          Directory.CreateDirectory(rbFresh);
          File.WriteAllText(Path.Combine(rbFresh, "partial.txt"), "junk");
          RollbackPluginDirectory(rbFresh, "", false);
          if (Directory.Exists(rbFresh)) throw new Exception("Rollback nao removeu pasta parcial da instalacao limpa!");
          string rbCur = Path.Combine(sbx, "rb_cur");
          string rbBak = Path.Combine(sbx, "rb_bak");
          Directory.CreateDirectory(rbCur);
          Directory.CreateDirectory(rbBak);
          File.WriteAllText(Path.Combine(rbBak, "old.txt"), "v1");
          File.WriteAllText(Path.Combine(rbCur, "old.txt"), "corrupted");
          File.WriteAllText(Path.Combine(rbCur, "new_orphan.txt"), "leftover");
          RollbackPluginDirectory(rbCur, rbBak, true);
          if (File.Exists(Path.Combine(rbCur, "new_orphan.txt"))) throw new Exception("Rollback manteve arquivo orfao novo!");
          if (File.ReadAllText(Path.Combine(rbCur, "old.txt")) != "v1") throw new Exception("Rollback nao restaurou conteudo anterior!");
          return "Rollback limpo validado em ambos os cenarios";
        });

        RunCase("T20 Validacao estrita de URLs GitHub (HTTPS + hosts oficiais)", (_) => {
          if (IsAllowedGithubDownloadUrl("http://github.com/Klastein/Repage-SteamGrid/releases/download/v6.5.0/a.zip", true)) throw new Exception("Aceitou HTTP!");
          if (IsAllowedGithubDownloadUrl("https://evil-githubusercontent.com/a.zip", true)) throw new Exception("Aceitou host spoofado!");
          if (IsAllowedGithubDownloadUrl("https://github.com/OtherUser/OtherRepo/releases/download/v1/a.zip", false)) throw new Exception("Aceitou outro repo!");
          if (!IsAllowedGithubDownloadUrl("https://objects.githubusercontent.com/github-production-release-asset-123/a.zip", true)) throw new Exception("Rejeitou CDN oficial!");
          return "Hosts oficiais aceitos e spoof/HTTP/repo externo bloqueados";
        });

        RunCase("T21 Deteccao por subpastas customizadas (Steam, millennium, plugins, repage-steamgrid)", (_) => {
          DetectSteamAndMillennium(vRoot);
          if (!HasMillennium || !string.Equals(PluginsDir, vPlug, StringComparison.OrdinalIgnoreCase)) throw new Exception("Falhou raiz Steam");
          DetectSteamAndMillennium(Path.Combine(vRoot, "millennium"));
          if (!HasMillennium || !string.Equals(PluginsDir, vPlug, StringComparison.OrdinalIgnoreCase)) throw new Exception("Falhou subpasta millennium");
          DetectSteamAndMillennium(vPlug);
          if (!HasMillennium || !string.Equals(PluginsDir, vPlug, StringComparison.OrdinalIgnoreCase)) throw new Exception("Falhou subpasta plugins");
          DetectSteamAndMillennium(vTarget);
          if (!HasMillennium || !string.Equals(PluginsDir, vPlug, StringComparison.OrdinalIgnoreCase)) throw new Exception("Falhou subpasta repage-steamgrid");
          return "Todos os 4 niveis de caminho normalizados corretamente";
        });

        RunCase("T22 config.json existente porem VAZIO (0 bytes e BOM+espacos)", (_) => {
          DetectSteamAndMillennium(vRoot);
          Directory.CreateDirectory(Path.GetDirectoryName(vCfg));
          File.WriteAllBytes(vCfg, new byte[0]);
          if (!SetPluginEnabledInMillennium(true) || !IsPluginEnabledInMillennium()) throw new Exception("Falhou ao inicializar config.json de 0 bytes!");
          if (!IsValidJsonObject(File.ReadAllText(vCfg, Encoding.UTF8))) throw new Exception("JSON invalido apos inicializar arquivo 0 bytes!");
          File.WriteAllBytes(vCfg, new byte[] { 0xEF, 0xBB, 0xBF, 0x20, 0x0D, 0x0A });
          if (!SetPluginEnabledInMillennium(true) || !IsPluginEnabledInMillennium()) throw new Exception("Falhou ao inicializar config.json com BOM+espacos!");
          byte[] outB = File.ReadAllBytes(vCfg);
          if (outB.Length >= 3 && outB[0] == 0xEF && outB[1] == 0xBB && outB[2] == 0xBF) throw new Exception("Gravou BOM no config.json!");
          return "0 bytes e BOM+espacos inicializados com JSON valido sem BOM";
        });

        RunCase("T23 config.json ja ativado (idempotente sem reescrever bytes nem perder chaves)", (_) => {
          DetectSteamAndMillennium(vRoot);
          string alreadyCfg = "{\n  \"general\": { \"theme\": \"dark\", \"port\": 9999 },\n  \"plugins\": {\n    \"enabledPlugins\": [\n      \"steam-librarian\",\n      \"repage-steamgrid\"\n    ]\n  }\n}\n";
          File.WriteAllText(vCfg, alreadyCfg, new UTF8Encoding(false));
          string beforeSha = ComputeFileSha256(vCfg);
          if (!SetPluginEnabledInMillennium(true)) throw new Exception("Retornou false para config ja ativada!");
          if (ComputeFileSha256(vCfg) != beforeSha) throw new Exception("Alterou bytes desnecessariamente quando ja estava ativado!");
          if (!IsPluginEnabledInMillennium()) throw new Exception("Nao reconheceu repage-steamgrid ja ativo!");
          return "Idempotente: retornou true preservando SHA-256 exato";
        });

        RunCase("T24 config.json travado (FileShare.None) e somente-leitura (ReadOnly) falham seguro", (_) => {
          DetectSteamAndMillennium(vRoot);
          string lockedCfg = "{\n  \"plugins\": {\n    \"enabledPlugins\": [\n      \"steam-librarian\"\n    ]\n  }\n}\n";
          File.WriteAllText(vCfg, lockedCfg, new UTF8Encoding(false));
          string origSha = ComputeFileSha256(vCfg);
          using (FileStream lfs = new FileStream(vCfg, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
            if (SetPluginEnabledInMillennium(true)) throw new Exception("Deveria retornar false com arquivo travado!");
          }
          if (ComputeFileSha256(vCfg) != origSha) throw new Exception("Corrompeu arquivo apos lock!");
          if (File.Exists(vCfg + ".repage_tmp")) throw new Exception("Deixou .repage_tmp apos lock!");
          File.SetAttributes(vCfg, FileAttributes.ReadOnly);
          try {
            if (SetPluginEnabledInMillennium(true)) throw new Exception("Deveria retornar false com arquivo ReadOnly!");
          } finally {
            try { File.SetAttributes(vCfg, FileAttributes.Normal); } catch {}
          }
          if (ComputeFileSha256(vCfg) != origSha) throw new Exception("Alterou arquivo ReadOnly!");
          if (IsPluginEnabledInMillennium()) throw new Exception("Reportou autoEnabled=true mesmo apos falha de escrita!");
          return "Lock e ReadOnly retornaram false intactos (autoEnabled=false para aviso manual na UI)";
        });
      } finally {
        SteamDir = origSteam; PluginsDir = origPlugins; CustomSelectedPath = origCustom;
        InstalledVersion = origVer; AutoEnabledInConfig = origAuto; DidAutoEnableThisSession = origDidAuto;
        DidUninstallThisSession = origDidUn; ConfigCleanPending = origPend; HasMillennium = origHasMill;
        if (realCfgBackupBytes != null && !string.IsNullOrEmpty(realCfg) && File.Exists(realCfg)) {
          try {
            string curSha = ComputeFileSha256(realCfg);
            if (curSha != realCfgOrigSha) {
              File.WriteAllBytes(realCfg, realCfgBackupBytes);
              TLog("[RESTORE] config.json real restaurado do backup (SHA-256=" + ComputeFileSha256(realCfg) + ")");
            } else {
              TLog("[RESTORE_VERIFY] config.json real confirmado intacto (SHA-256=" + curSha + ")");
            }
          } catch (Exception rEx) {
            TLog("[RESTORE_WARN] Falha ao restaurar automaticamente (backup em " + realCfgTempBak + "): " + rEx.Message);
          }
        }
        try { if (File.Exists(realCfgTempBak)) File.Delete(realCfgTempBak); } catch {}
        try { if (Directory.Exists(sbx)) { SafeCleanDirectoryContents(sbx); Directory.Delete(sbx, true); } } catch {}
        DetectSteamAndMillennium(CustomSelectedPath);
        TLog("[CLEANUP] Sandbox removida e ambiente restaurado: " + passed + "/" + total + " testes passaram.");
      }
      return "{\"ok\":" + (passed == total ? "true" : "false") + ",\"passed\":" + passed + ",\"total\":" + total + ",\"log\":\"" + EscapeJson(tlog.ToString()) + "\"}";
#endif
    }

    static void HandleHttpRequest(HttpListenerContext ctx) {
      try {
        HttpListenerRequest req = ctx.Request;
        HttpListenerResponse res = ctx.Response;
        string host = req.Url.Host ?? "";
        if (host != "127.0.0.1" && host != "localhost") {
          res.StatusCode = 403; res.Close(); return;
        }
        string p = req.Url.AbsolutePath;

        if (p == "/") {
          byte[] b = Encoding.UTF8.GetBytes(HtmlPayload);
          res.ContentType = "text/html; charset=utf-8";
          res.ContentLength64 = b.Length;
          res.OutputStream.Write(b, 0, b.Length);
          res.Close();
          return;
        }
        if (p == "/favicon.ico") {
          res.ContentType = "image/x-icon";
          res.ContentLength64 = FaviconBytes.Length;
          if (FaviconBytes.Length > 0) res.OutputStream.Write(FaviconBytes, 0, FaviconBytes.Length);
          res.Close();
          return;
        }
        if (p.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)) {
          string tok = req.Headers["X-Repage-Token"] ?? "";
          if (!string.Equals(tok, SessionToken, StringComparison.Ordinal)) {
            Log("AUTH_BLOCK", "Blocked request without valid X-Repage-Token to " + p);
            res.StatusCode = 403; res.Close(); return;
          }
          bool isPostOnly = (p == "/api/install" || p == "/api/uninstall" || p == "/api/shutdown-steam" ||
                             p == "/api/restart-steam" || p == "/api/pick-folder" || p == "/api/reset-folder" ||
                             p == "/api/open-folder" || p == "/api/quit" || p == "/api/dev-selftest");
          if (isPostOnly && !string.Equals(req.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase)) {
            res.StatusCode = 405; res.Close(); return;
          }
        }
        if (p == "/api/ping") { SendJson(res, "{\"ok\":true}"); return; }
        if (p == "/api/log") {
          string text = "";
          lock (LogLock) {
            try {
              if (File.Exists(LogFilePath)) {
                using (FileStream fs = new FileStream(LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8)) {
                  text = sr.ReadToEnd();
                }
              }
            } catch {}
            if (string.IsNullOrEmpty(text)) text = LogBuf.ToString();
          }
          SendJson(res, "{\"ok\":true,\"log\":\"" + EscapeJson(text) + "\"}");
          return;
        }
        if (p == "/api/check") {
          CheckGithubLatest();
          DetectSteamAndMillennium(CustomSelectedPath);
          AutoEnabledInConfig = IsPluginEnabledInMillennium();
          Log("API_CHECK", "Online=" + IsOnline + " | HasMill=" + HasMillennium + " | Installed=" + InstalledVersion + " | Latest=" + LatestVersion + " | AutoEnabled=" + AutoEnabledInConfig + " | SteamRunning=" + IsSteamOrHelperRunning());
          SendJson(res, BuildStatusJson(false));
          return;
        }
        if (p == "/api/reset-folder") {
          Log("API_RESET_FOLDER", "Resetting custom folder to automatic detection");
          CustomSelectedPath = "";
          DetectSteamAndMillennium("");
          AutoEnabledInConfig = IsPluginEnabledInMillennium();
          SendJson(res, BuildStatusJson(false));
          return;
        }
        if (p == "/api/pick-folder") {
          if (Interlocked.CompareExchange(ref PickingFolderFlag, 1, 0) != 0) { SendJson(res, "{\"picked\":false}"); return; }
          string chosen = "";
          string pickerTitle = req.QueryString["title"] ?? "";
          try {
            string initDir = (!string.IsNullOrEmpty(PluginsDir) && Directory.Exists(PluginsDir)) ? PluginsDir : SteamDir;
            ManualResetEvent done = new ManualResetEvent(false);
            if (MainWindow != null && !MainWindow.IsDisposed) {
              MainWindow.BeginInvoke((MethodInvoker)delegate {
                try { chosen = PickFolderModern(MainWindow.Handle, initDir, pickerTitle); }
                finally { done.Set(); }
              });
              done.WaitOne();
            }
          } finally { Interlocked.Exchange(ref PickingFolderFlag, 0); }
          Log("PICK_FOLDER", "Chosen=" + chosen);
          if (!string.IsNullOrEmpty(chosen)) {
            CustomSelectedPath = chosen;
            DetectSteamAndMillennium(CustomSelectedPath);
            SendJson(res, BuildStatusJson(true));
          } else {
            SendJson(res, "{\"picked\":false}");
          }
          return;
        }
        if (p == "/api/install") {
          bool clean = req.QueryString["clean"] == "1";
          lock (InstallLock) {
            if (InstallStatus == "running") { SendJson(res, "{\"ok\":true}"); return; }
            InstallStatus = "running";
            InstallPercent = 4;
            InstallStepCode = "connecting";
            DownloadedKb = 0;
            LastError = "";
          }
          Thread t = new Thread(() => RunInstallWorker(clean));
          t.IsBackground = true;
          t.Start();
          SendJson(res, "{\"ok\":true}");
          return;
        }
        if (p == "/api/uninstall") {
          bool cleanCfg = (req.QueryString["clean"] == "1");
          string err = UninstallPlugin(cleanCfg);
          if (string.IsNullOrEmpty(err)) SendJson(res, "{\"ok\":true,\"steamRunning\":" + (IsSteamOrHelperRunning() ? "true" : "false") + ",\"configCleanPending\":" + (ConfigCleanPending ? "true" : "false") + "}");
          else SendJson(res, "{\"ok\":false,\"error\":\"" + EscapeJson(err) + "\"}");
          return;
        }
        if (p == "/api/shutdown-steam") {
          bool closed = SafeShutdownSteamOnly();
          SendJson(res, "{\"ok\":" + (closed ? "true" : "false") + ",\"steamRunning\":" + (IsSteamOrHelperRunning() ? "true" : "false") + "}");
          return;
        }

        if (p == "/api/progress") {
          SendJson(res, "{\"status\":\"" + EscapeJson(InstallStatus) + "\",\"percent\":" + InstallPercent + ",\"stepCode\":\"" + EscapeJson(InstallStepCode) + "\",\"kb\":" + DownloadedKb + ",\"steamRunning\":" + (IsSteamOrHelperRunning() ? "true" : "false") + ",\"autoEnabled\":" + (AutoEnabledInConfig ? "true" : "false") + ",\"error\":\"" + EscapeJson(LastError) + "\"}");
          return;
        }
        if (p == "/api/dev-selftest") {
          string stJson = RunDevSelfTestSuite();
          SendJson(res, stJson);
          return;
        }
        if (p == "/api/open-folder") {
          if (string.IsNullOrEmpty(SteamDir) && string.IsNullOrEmpty(PluginsDir)) {
            SendJson(res, "{\"ok\":false}");
            return;
          }
          string basePlugins = !string.IsNullOrEmpty(PluginsDir) ? PluginsDir : Path.Combine(SteamDir, "plugins");
          string target = Path.Combine(basePlugins, "repage-steamgrid");
          if (!Directory.Exists(target)) target = Directory.Exists(basePlugins) ? basePlugins : SteamDir;
          Log("API_OPEN_FOLDER", "Opening folder: " + target);
          if (!string.IsNullOrEmpty(target) && Directory.Exists(target) && !HasReparsePointInChain(target)) {
            try { Process.Start("explorer.exe", QuoteWindowsArg(target)); } catch {}
          }
          SendJson(res, "{\"ok\":true}");
          return;
        }
        if (p == "/api/restart-steam") {
          string mode = req.QueryString["mode"] ?? "restart";
          Log("API_STEAM", "Requested Steam action mode=" + mode + " (SteamRunning=" + IsSteamOrHelperRunning() + ", DidAutoEnable=" + DidAutoEnableThisSession + ", DidUninstall=" + DidUninstallThisSession + ")");
          Thread st = new Thread(() => {
            if (mode == "start") LaunchSteamOnly();
            else SafeRestartSteam();
          });
          st.IsBackground = true;
          st.Start();
          SendJson(res, "{\"ok\":true}");
          return;
        }
        if (p == "/api/quit") {
          Log("QUIT", "Close requested via /api/quit");
          SendJson(res, "{\"ok\":true}");
          new Thread(() => {
            Thread.Sleep(70);
            try {
              if (MainWindow != null && !MainWindow.IsDisposed) {
                MainWindow.BeginInvoke((MethodInvoker)delegate {
                  try { MainWindow.Close(); } catch {}
                  try { Application.Exit(); } catch {}
                });
              }
            } catch {}
            Thread.Sleep(350);
            Environment.Exit(0);
          }).Start();
          return;
        }
        res.StatusCode = 404;
        res.Close();
      } catch (Exception ex) {
        Log("HTTP_ERR", ex.Message);
        try { ctx.Response.Close(); } catch {}
      }
    }

    static void RunServer(HttpListener listener) {
      while (listener.IsListening) {
        HttpListenerContext ctx = null;
        try { ctx = listener.GetContext(); } catch { break; }
        ThreadPool.QueueUserWorkItem(_ => HandleHttpRequest(ctx));
      }
    }
  }

  static class NativeUiRunner {
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(string url, string loaderDir) {
      if (!string.IsNullOrEmpty(loaderDir)) {
        try { CoreWebView2Environment.SetLoaderDllFolderPath(loaderDir); } catch (Exception ex) { Program.Log("WV2_LOADER_ERR", ex.Message); }
      }
      NativeSetupForm form = new NativeSetupForm(url);
      Program.MainWindow = form;
      Application.Run(form);
    }
  }

  class NativeSetupForm : Form {
    string appUrl;
    WebView2 webView;
    double initialZoomFactor = 1.0;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public NativeSetupForm(string url) {
      appUrl = url;
      Text = "Repage SteamGrid Setup";
      float sx = 1f, sy = 1f;
      try {
        using (Graphics g = CreateGraphics()) {
          sx = Math.Max(1f, g.DpiX / 96f);
          sy = Math.Max(1f, g.DpiY / 96f);
        }
      } catch {}
      Rectangle wa = Screen.PrimaryScreen.WorkingArea;
      int cw = Math.Min((int)Math.Round(780 * sx), Math.Max(520, wa.Width - 40));
      int ch = Math.Min((int)Math.Round(540 * sy), Math.Max(380, wa.Height - 60));
      double fitScale = Math.Min((double)cw / (780.0 * sx), (double)ch / (540.0 * sy));
      if (fitScale > 0.4 && fitScale < 0.995) initialZoomFactor = fitScale;
      ClientSize = new Size(cw, ch);
      FormBorderStyle = FormBorderStyle.FixedSingle;
      MaximizeBox = false;
      StartPosition = FormStartPosition.CenterScreen;
      BackColor = Color.FromArgb(7, 7, 12);
      try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch {}

      webView = new WebView2();
      webView.Dock = DockStyle.Fill;
      webView.DefaultBackgroundColor = Color.FromArgb(7, 7, 12);
      Controls.Add(webView);
      Shown += OnFormShown;
    }

    protected override void OnHandleCreated(EventArgs e) {
      base.OnHandleCreated(e);
      try {
        int dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        int capBgr = 0x0010080A;
        DwmSetWindowAttribute(Handle, 35, ref capBgr, 4);
      } catch {}
    }

    async void OnFormShown(object sender, EventArgs e) {
      try {
        string userData = Path.Combine(Path.GetTempPath(), "RepageSetup_WV2_Data");
        Directory.CreateDirectory(userData);
        CoreWebView2EnvironmentOptions opts = new CoreWebView2EnvironmentOptions("--disable-features=Translate,msEdgeTranslate,msEdgeSidebarV2,msAccountSync --no-first-run --no-default-browser-check");
        CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userData, opts);
        await webView.EnsureCoreWebView2Async(env);
        CoreWebView2Settings s = webView.CoreWebView2.Settings;
        s.AreDefaultContextMenusEnabled = false;
        s.AreDevToolsEnabled = false;
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        s.AreBrowserAcceleratorKeysEnabled = false;
        s.IsBuiltInErrorPageEnabled = false;
        s.IsGeneralAutofillEnabled = false;
        s.IsPasswordAutosaveEnabled = false;
        if (initialZoomFactor < 0.995) { try { webView.ZoomFactor = initialZoomFactor; } catch {} }
        webView.CoreWebView2.WindowCloseRequested += (ws, we) => { try { Close(); } catch {} };
        webView.Source = new Uri(appUrl);
        Program.Log("WV2", "Native WebView2 host initialized successfully");
      } catch (Exception ex) {
        Program.Log("WV2_FATAL", ex.Message);
        DialogResult dr = MessageBox.Show(
          this,
          Program.GetLocalizedSetupMsg("wv2_missing") + "\n\n" + ex.Message + "\n\nhttps://developer.microsoft.com/microsoft-edge/webview2/",
          "Repage SteamGrid Setup",
          MessageBoxButtons.OKCancel,
          MessageBoxIcon.Warning
        );
        if (dr == DialogResult.OK) {
          try { Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/") { UseShellExecute = true }); } catch {}
        }
        Close();
      }
    }
  }
}