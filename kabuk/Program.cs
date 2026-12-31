using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Gold26Kabuk
{
    internal static class Program
    {
        private static Mutex tekPencere;

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [STAThread]
        private static void Main()
        {
            bool yeni;
            tekPencere = new Mutex(true, "GOLD26_KABUK_TEK_PENCERE", out yeni);
            if (!yeni)
            {
                AcikPencereyiOneGetir();
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new AnaPencere());
            GC.KeepAlive(tekPencere);
        }

        private static void AcikPencereyiOneGetir()
        {
            try
            {
                int kendiId = Process.GetCurrentProcess().Id;
                foreach (Process p in Process.GetProcessesByName("GOLD26"))
                {
                    if (p.Id != kendiId && p.MainWindowHandle != IntPtr.Zero)
                    {
                        if (IsIconic(p.MainWindowHandle))
                            ShowWindowAsync(p.MainWindowHandle, 9); // SW_RESTORE
                        else
                            ShowWindowAsync(p.MainWindowHandle, 5); // SW_SHOW
                        SetForegroundWindow(p.MainWindowHandle);
                        return;
                    }
                }
            }
            catch { }
        }
    }

    internal class AnaPencere : Form, IMessageFilter
    {
        private const string Adres = "http://127.0.0.1:3626/";
        private static readonly HttpClient Istemci = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };

        // Tus, programin icindeki sayfaya gider; kabuk penceresi dogrudan goremez.
        // Bu kucuk betik sayfada F11/F5/Esc tuslarini yakalayip kabuga haber verir.
        private const string TusBetigi =
            "window.addEventListener('keydown',function(e){try{" +
            "if(e.key==='F11'){e.preventDefault();window.chrome.webview.postMessage('TAM_EKRAN');}" +
            "else if(e.key==='F5'||((e.ctrlKey||e.metaKey)&&(e.key==='r'||e.key==='R'))){e.preventDefault();window.chrome.webview.postMessage('YENILE');}" +
            "else if(e.key==='Escape'){window.chrome.webview.postMessage('ESC');}" +
            "}catch(_){}},true);";

        private readonly WebView2 web;
        private readonly Label yukleniyor;
        private bool tamEkran;
        private FormWindowState oncekiDurum;
        private DateTime sonTusZamani = DateTime.MinValue;
        private string sonEylem;

        public AnaPencere()
        {
            Text = "GOLD 26 Muhasebe ERP";
            WindowState = FormWindowState.Maximized;
            MinimumSize = new Size(1024, 640);
            BackColor = Color.White;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            yukleniyor = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 16f),
                Text = "GOLD 26 açılıyor..."
            };
            Controls.Add(yukleniyor);

            web = new WebView2 { Dock = DockStyle.Fill, Visible = false };
            Controls.Add(web);
            Application.AddMessageFilter(this);
        }

        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            await BaslatAsync();
        }

        private async Task BaslatAsync()
        {
            if (!await SunucuCalisiyorMu())
            {
                if (!SunucuyuBaslat())
                {
                    HataGoster("Program sunucusu başlatılamadı.\n\nGOLD26.exe, program klasörünün içinde olmalı (sunucu.ps1 ile aynı klasörde).");
                    Close();
                    return;
                }
                bool hazir = false;
                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(400);
                    if (await SunucuCalisiyorMu()) { hazir = true; break; }
                }
                if (!hazir)
                {
                    HataGoster("Program sunucusu cevap vermiyor.\n\nBilgisayarı yeniden başlatıp tekrar deneyin, sorun sürerse satıcıyı arayın.");
                    Close();
                    return;
                }
            }

            string calismaZamani = null;
            try { calismaZamani = CoreWebView2Environment.GetAvailableBrowserVersionString(); } catch { }
            if (string.IsNullOrEmpty(calismaZamani))
            {
                HataGoster("Program penceresi için gerekli parça (WebView2) bu bilgisayarda yok.\n\nAçılan sayfadan kurup programı tekrar açın.");
                try { Process.Start("https://go.microsoft.com/fwlink/p/?LinkId=2124703"); } catch { }
                Close();
                return;
            }

            try
            {
                string veriKlasoru = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "GOLD26", "WebView2");
                Directory.CreateDirectory(veriKlasoru);
                CoreWebView2Environment ortam = await CoreWebView2Environment.CreateAsync(null, veriKlasoru, null);
                await web.EnsureCoreWebView2Async(ortam);
            }
            catch (Exception ex)
            {
                HataGoster("Program penceresi açılamadı.\n\n" + ex.Message);
                Close();
                return;
            }

            CoreWebView2Settings ayarlar = web.CoreWebView2.Settings;
            ayarlar.AreDevToolsEnabled = false;
            ayarlar.IsStatusBarEnabled = false;
            ayarlar.AreBrowserAcceleratorKeysEnabled = false;

            web.CoreWebView2.NewWindowRequested += (s, args) =>
            {
                args.Handled = true;
                if (args.Uri != null && (args.Uri.StartsWith("http://") || args.Uri.StartsWith("https://")))
                {
                    try { Process.Start(args.Uri); } catch { }
                }
            };

            web.CoreWebView2.PermissionRequested += (s, args) =>
            {
                if (args.PermissionKind == CoreWebView2PermissionKind.Camera ||
                    args.PermissionKind == CoreWebView2PermissionKind.Microphone ||
                    args.PermissionKind == CoreWebView2PermissionKind.Notifications ||
                    args.PermissionKind == CoreWebView2PermissionKind.GeoLocation)
                {
                    args.State = CoreWebView2PermissionState.Allow;
                }
            };

            // Yedek yol: bazi durumlarda hizlandirici tus olayi da gelir.
            web.CoreWebView2.AcceleratorKeyPressed += (s, args) =>
            {
                if (args.KeyEventKind != CoreWebView2KeyEventKind.KeyDown) return;
                bool ctrl = (Control.ModifierKeys & Keys.Control) == Keys.Control;
                if (args.VirtualKey == 0x74 || (ctrl && args.VirtualKey == 0x52)) // F5 veya Ctrl+R
                {
                    args.Handled = true;
                    TusIsle("YENILE");
                }
                else if (args.VirtualKey == 0x7A) // F11
                {
                    args.Handled = true;
                    TusIsle("TAM_EKRAN");
                }
            };

            // Ana yol: sayfadaki betigin gonderdigi tus haberleri.
            web.CoreWebView2.WebMessageReceived += (s, args) =>
            {
                string mesaj = null;
                try { mesaj = args.TryGetWebMessageAsString(); } catch { }
                if (mesaj != null) TusIsle(mesaj);
            };

            web.CoreWebView2.ProcessFailed += (s, args) =>
            {
                try { web.Reload(); } catch { }
            };

            web.NavigationCompleted += (s, args) =>
            {
                yukleniyor.Visible = false;
                web.Visible = true;
                web.Focus();
            };

            try { await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(TusBetigi); } catch { }

            web.Source = new Uri(Adres + "?v=" + DateTime.Now.ToString("yyyyMMddHHmmss"));
        }

        // Ayni tus birden cok yoldan gelebilir; kisa sure icinde tekrari yoksay.
        private void TusIsle(string eylem)
        {
            DateTime simdi = DateTime.Now;
            if (eylem == sonEylem && (simdi - sonTusZamani).TotalMilliseconds < 400) return;
            sonEylem = eylem;
            sonTusZamani = simdi;

            if (eylem == "YENILE")
            {
                try { if (web.CoreWebView2 != null) web.Reload(); } catch { }
            }
            else if (eylem == "TAM_EKRAN")
            {
                TamEkranDegistir();
            }
            else if (eylem == "ESC" && tamEkran)
            {
                TamEkranDegistir();
            }
        }

        // Odak sayfada degilken (acilis ekrani gibi) tuslar buradan yakalanir.
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != 0x0100) return false; // WM_KEYDOWN
            int tus = m.WParam.ToInt32();
            bool ctrl = (Control.ModifierKeys & Keys.Control) == Keys.Control;
            if (tus == 0x74 || (ctrl && tus == 0x52)) // F5 veya Ctrl+R
            {
                TusIsle("YENILE");
                return true;
            }
            if (tus == 0x7A) // F11
            {
                TusIsle("TAM_EKRAN");
                return true;
            }
            if (tus == 0x1B && tamEkran) // Esc
            {
                TusIsle("ESC");
                return true;
            }
            return false;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            Application.RemoveMessageFilter(this);
            base.OnFormClosed(e);
        }

        private async Task<bool> SunucuCalisiyorMu()
        {
            try
            {
                using (HttpResponseMessage cevap = await Istemci.GetAsync(Adres + "auth/status"))
                {
                    string icerik = await cevap.Content.ReadAsStringAsync();
                    return icerik != null && icerik.IndexOf("\"version\"", StringComparison.Ordinal) >= 0;
                }
            }
            catch { return false; }
        }

        private bool SunucuyuBaslat()
        {
            try
            {
                string klasor = AppDomain.CurrentDomain.BaseDirectory;
                string betik = Path.Combine(klasor, "sunucu.ps1");
                if (!File.Exists(betik)) return false;
                ProcessStartInfo bilgi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + betik + "\"",
                    WorkingDirectory = klasor,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                Process.Start(bilgi);
                return true;
            }
            catch { return false; }
        }

        private void TamEkranDegistir()
        {
            if (!tamEkran)
            {
                oncekiDurum = WindowState;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                Bounds = Screen.PrimaryScreen.Bounds;
                tamEkran = true;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                WindowState = oncekiDurum == FormWindowState.Maximized
                    ? FormWindowState.Maximized
                    : FormWindowState.Normal;
                tamEkran = false;
            }
        }

        private static void HataGoster(string mesaj)
        {
            MessageBox.Show(mesaj, "GOLD 26 Muhasebe ERP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
