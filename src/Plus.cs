// Cryonix 2.4 : le bilan du PC et le detail d'une session.
// L'idee d'un controle avant de jouer et d'une page par session vient de PengVIn (GPL-3.0-or-later) ; le code est a Cryonix.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Cryonix
{
    /// Les FPS d'une session toutes les cinq secondes de jeu, et ses coupures. Un petit fichier par session.
    sealed class Curve
    {
        public float[] Fps = new float[0];
        /// Secondes de jeu, puis duree de la coupure en millisecondes.
        public readonly List<KeyValuePair<int, int>> Cuts = new List<KeyValuePair<int, int>>();

        public string Save()
        {
            var a = new StringBuilder("fps");
            foreach (float v in Fps) a.Append(' ').Append(v.ToString("0.0", CultureInfo.InvariantCulture));
            a.Append("\ncoupures");
            foreach (KeyValuePair<int, int> c in Cuts) a.Append(' ').Append(c.Key.ToString(CultureInfo.InvariantCulture)).Append(':').Append(c.Value.ToString(CultureInfo.InvariantCulture));
            return a.Append('\n').ToString();
        }

        public static Curve Load(string text)
        {
            var c = new Curve();
            var fps = new List<float>();
            foreach (string line in text.Split(new[] { '\n' }))
            {
                string[] p = line.Trim().Split(new[] { ' ' });
                for (int i = 1; i < p.Length; i++)
                {
                    float v; int at, ms;
                    string[] two = p[i].Split(new[] { ':' });
                    if (p[0] == "fps" && float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) fps.Add(v);
                    else if (p[0] == "coupures" && two.Length == 2 && int.TryParse(two[0], out at) && int.TryParse(two[1], out ms)) c.Cuts.Add(new KeyValuePair<int, int>(at, ms));
                }
            }
            c.Fps = fps.ToArray();
            return c.Fps.Length < 2 ? null : c;
        }

        public int Longest { get { int most = 0; foreach (KeyValuePair<int, int> c in Cuts) most = Math.Max(most, c.Value); return most; } }

        /// Les dix minutes ou il y a eu le plus de coupures. Faux si la session est trop courte ou si rien ne ressort.
        public bool Worst(out int from, out int count)
        {
            from = count = 0;
            if (Fps.Length * 5 < 1800) return false;
            for (int start = 0; start < Fps.Length * 5; start += 300)
            {
                int n = 0;
                foreach (KeyValuePair<int, int> c in Cuts) if (c.Key >= start && c.Key < start + 600) n++;
                if (n > count) { count = n; from = start; }
            }
            return count >= 5 && count * (Fps.Length / 120.0) > Cuts.Count * 1.5;
        }
    }

    enum Grade { Good, Note, Warn }

    struct Check
    {
        public string Name, Says, Fix;
        public Grade Mark;
        public Check(string name, string says, Grade mark, string fix) { Name = name; Says = says; Mark = mark; Fix = fix; }
    }

    /// Ce qui ralentit souvent le jeu, controle avant de jouer. Rien n'est modifie.
    static class Checkup
    {
        // --- Windows

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
            public ushort Spec, Driver, Size, Extra;
            public uint Fields;
            public int X, Y;
            public uint Orientation, Output;
            public short Colour, Duplex, YRes, TrueType, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
            public ushort LogPixels;
            public uint Bits, Width, Height, Flags, Hertz, IcmMethod, IcmIntent, Media, Dither, Reserved1, Reserved2, PanWidth, PanHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DevMode found);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint create, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(IntPtr device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);

        /// 1 : un disque dur, 0 : un SSD, -1 : Windows ne le dit pas. Le disque n'est ni lu ni ecrit.
        static int Spins(string root)
        {
            IntPtr disk = IntPtr.Zero;
            try
            {
                disk = CreateFile(@"\\.\" + root.Substring(0, 2), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (disk == new IntPtr(-1)) return -1;
                var ask = new byte[12];
                ask[0] = 7; // StorageDeviceSeekPenaltyProperty
                var says = new byte[12];
                int got;
                return DeviceIoControl(disk, 0x2D1400, ask, ask.Length, says, says.Length, out got, IntPtr.Zero) && got >= 9 ? says[8] != 0 ? 1 : 0 : -1;
            }
            catch (Exception) { return -1; }
            finally { if (disk != IntPtr.Zero && disk != new IntPtr(-1)) CloseHandle(disk); }
        }

        static bool Screen(out uint width, out uint height, out uint now, out uint most)
        {
            width = height = now = most = 0;
            try
            {
                var m = new DevMode();
                m.Size = (ushort)Marshal.SizeOf(typeof(DevMode));
                if (!EnumDisplaySettings(null, -1, ref m)) return false;
                width = m.Width; height = m.Height; now = most = m.Hertz;
                for (int i = 0; i < 2000 && EnumDisplaySettings(null, i, ref m); i++)
                    if (m.Width == width && m.Height == height) most = Math.Max(most, m.Hertz);
                return now > 1;
            }
            catch (Exception) { return false; }
        }

        static string Plan()
        {
            try
            {
                IntPtr p;
                if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return "";
                string id = ((Guid)Marshal.PtrToStructure(p, typeof(Guid))).ToString();
                LocalFree(p);
                return id;
            }
            catch (Exception) { return ""; }
        }

        /// Ce que le pilote NVIDIA dit de la carte, par son propre outil. Vide s'il manque ou ne repond pas.
        static string Smi()
        {
            string exe = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
            if (!File.Exists(exe)) return "";
            try
            {
                var info = new ProcessStartInfo(exe, "--query-gpu=driver_version,pcie.link.width.current,pcie.link.width.max,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits");
                info.UseShellExecute = false;
                info.CreateNoWindow = info.RedirectStandardOutput = true;
                using (Process p = Process.Start(info))
                {
                    string said = "";
                    var read = new Thread(delegate() { try { said = p.StandardOutput.ReadToEnd(); } catch (Exception) { } });
                    read.IsBackground = true;
                    read.Start();
                    if (!p.WaitForExit(8000)) { try { p.Kill(); } catch (Exception) { } return ""; }
                    read.Join(1000);
                    return said;
                }
            }
            catch (Exception) { return ""; }
        }

        // --- les avis : des fonctions simples, essayees par --selftest

        static string Go(double v) { return v.ToString(v < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + T.S(" Go", " GB"); }

        /// said : pilote, voies PCIe du moment, voies au mieux, Mo pris, Mo en tout, degres.
        public static List<Check> Card(string card, string said)
        {
            var all = new List<Check>();
            string name = T.S("Carte graphique", "Graphics card"), shown = card.Replace("NVIDIA ", "");
            string[] p = (said ?? "").Split(new[] { '\n' })[0].Split(new[] { ',' });
            var v = new int[6];
            bool read = p.Length == 6;
            for (int i = 1; read && i < 6; i++) if (!int.TryParse(p[i].Trim(), out v[i])) v[i] = -1;
            if (!read) { all.Add(new Check(name, shown, Grade.Good, "")); return all; }
            shown += T.S(", pilote ", ", driver ") + p[0].Trim() + (v[5] > 0 ? ", " + v[5] + " °C" : "");
            if (v[1] > 0 && v[2] > v[1])
                all.Add(new Check(name, shown + ", PCIe ×" + v[1] + T.S(" sur ×", " of ×") + v[2], Grade.Warn, T.S("Elle est bridée. Vérifie qu'elle est bien enfoncée, dans le port du haut de la carte mère.", "It is held back. Check that it is firmly seated, in the top slot of the motherboard.")));
            else if (v[5] >= 80) all.Add(new Check(name, shown, Grade.Warn, T.S("Elle est déjà chaude avant de jouer. Dépoussière le boîtier et les ventilateurs.", "It is hot before you even play. Clean the case and the fans.")));
            else all.Add(new Check(name, shown, Grade.Good, ""));
            if (v[3] >= 0 && v[4] > 0)
                all.Add(new Check(T.S("Mémoire de la carte", "Video memory"), Go(v[3] / 1024.0) + T.S(" déjà pris sur ", " already used of ") + Go(v[4] / 1024.0), v[3] >= 1024 ? Grade.Warn : Grade.Good,
                    v[3] >= 1024 ? T.S("Ferme ton navigateur et les applis avec de la vidéo : le jeu manque déjà de cette mémoire.", "Close your browser and video apps: the game is already short of this memory.") : ""));
            return all;
        }

        public static Check Memory(double free, string heavy)
        {
            string name = T.S("RAM libre", "Free RAM");
            if (free <= 0) return new Check(name, T.S("Windows ne répond pas.", "Windows does not say."), Grade.Note, "");
            return free >= 8 ? new Check(name, Go(free), Grade.Good, "")
                : new Check(name, Go(free), Grade.Warn, heavy.Length > 0 ? T.S("Ferme si tu peux : ", "Close if you can: ") + heavy + "." : T.S("Il en faut 8. Redémarrer le PC en libère souvent.", "It takes 8. Restarting the PC often frees some."));
        }

        /// Le jeu reserve environ 18 Go en tout, RAM et fichier d'echange ensemble.
        public static Check Reserve(double free)
        {
            string name = T.S("Mémoire virtuelle", "Virtual memory");
            if (free <= 0) return new Check(name, T.S("Windows ne répond pas.", "Windows does not say."), Grade.Note, "");
            return free >= 20 ? new Check(name, Go(free) + T.S(" disponibles", " available"), Grade.Good, "")
                : new Check(name, Go(free) + T.S(" disponibles", " available"), Grade.Warn, T.S("Le jeu en réserve environ 18. Ferme des applis ou redémarre le PC.", "The game reserves about 18. Close some apps or restart the PC."));
        }

        public static Check Disk(string root, double free, int spins)
        {
            string name = T.S("Disque du jeu", "Game drive"), kind = spins == 1 ? T.S(", disque dur", ", hard drive") : spins == 0 ? ", SSD" : "";
            string says = root.Substring(0, 2) + " " + Go(free) + T.S(" libres", " free") + kind;
            if (free < 15) return new Check(name, says, Grade.Warn, T.S("Il reste peu de place. Garde au moins 15 Go pour les shaders et le cache.", "Little room left. Keep at least 15 GB for shaders and the cache."));
            return spins == 1 ? new Check(name, says, Grade.Note, T.S("Le jeu charge son décor depuis ce disque sans arrêt. Un SSD aiderait les textures en retard.", "The game keeps loading scenery from this drive. An SSD would help late textures."))
                : new Check(name, says, Grade.Good, "");
        }

        public static Check Screen(uint w, uint h, uint now, uint most)
        {
            string name = T.S("Écran principal", "Main screen"), says = w + " × " + h + T.S(" à ", " at ") + now + " Hz";
            return most > now + 5 ? new Check(name, says, Grade.Note, T.S("Il peut monter à ", "It can go up to ") + most + T.S(" Hz, dans Paramètres > Affichage > Affichage avancé.", " Hz, in Settings > Display > Advanced display."))
                : new Check(name, says, Grade.Good, "");
        }

        public static Check Power(string plan)
        {
            string name = T.S("Alimentation", "Power plan");
            if (plan == "a1841308-3541-4fab-bc81-f71556f20b4a")
                return new Check(name, T.S("Économies d'énergie", "Power saver"), Grade.Warn, T.S("Windows freine le processeur. Passe en Utilisation normale ou en Performances élevées.", "Windows slows the processor down. Switch to Balanced or High performance."));
            return new Check(name, plan == "381b4222-f694-41f0-9685-ff5bb260df2e" ? T.S("Utilisation normale", "Balanced") : plan == "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" ? T.S("Performances élevées", "High performance")
                : plan.Length == 0 ? T.S("Windows ne répond pas.", "Windows does not say.") : T.S("Mode personnalisé", "Custom plan"), plan.Length == 0 ? Grade.Note : Grade.Good, "");
        }

        public static Check Files(bool game, bool motor, bool update)
        {
            string name = T.S("Jeu et moteur", "Game and engine");
            if (!game) return new Check(name, T.S("Dossier du jeu introuvable", "Game folder not found"), Grade.Warn, T.S("Choisis-le dans Réglages > Jeu et Discord.", "Choose it in Settings > Game and Discord."));
            if (!motor) return new Check(name, T.S("Moteur introuvable", "Engine not found"), Grade.Warn, T.S("vodka.exe manque à côté de Cryonix.", "vodka.exe is missing next to Cryonix."));
            return update ? new Check(name, T.S("En place", "In place"), Grade.Note, T.S("Une nouvelle version du moteur attend dans Réglages > Moteur.", "A new engine version is waiting in Settings > Engine."))
                : new Check(name, T.S("En place", "In place"), Grade.Good, "");
        }

        /// Peut prendre quelques secondes : jamais dans la fenetre.
        public static List<Check> All(Engine engine, bool update)
        {
            var all = new List<Check>();
            all.Add(Files(engine.GameFound, File.Exists(engine.Exe), update));
            all.AddRange(Card(engine.Card, Smi()));
            double ram, pages;
            Pc.Memory(out ram);
            Pc.Reserve(out pages);
            string heavy = "";
            if (ram < 8) try { heavy = Pc.Heavy(!engine.Discord); } catch (Exception) { }
            all.Add(Memory(ram, heavy));
            all.Add(Reserve(pages));
            try
            {
                string root = Path.GetPathRoot(engine.GameFound ? engine.GameDir : engine.Root);
                all.Add(Disk(root, new DriveInfo(root).AvailableFreeSpace / 1073741824.0, Spins(root)));
            }
            catch (Exception) { }
            uint w, h, now, most;
            if (Screen(out w, out h, out now, out most)) all.Add(Screen(w, h, now, most));
            all.Add(Power(Plan()));
            return all;
        }
    }

    sealed partial class MainForm
    {
        // ---- page Bilan du PC

        List<Check> checks;
        bool checking;
        DateTime checkedAt;

        void Examine()
        {
            if (checking) return;
            checking = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<Check> found = null;
                try { found = Checkup.All(engine, updateReady); } catch (Exception x) { Oops(x); }
                Later(delegate { checking = false; if (found != null) { checks = found; checkedAt = DateTime.Now; } Invalidate(); });
            });
        }

        void Health(Graphics g)
        {
            Title(g, T.S("Bilan du PC", "PC check"), 52, Ink.Text, In, 84);
            Small(g, "again", checking ? T.S("Vérification…", "Checking…") : T.S("Vérifier à nouveau", "Check again"), new RectangleF(Out - 176, 98, 176, 38), Examine);
            if (checks == null) { Write(g, T.S("Cryonix regarde ta carte, ta mémoire et ton disque.", "Cryonix is looking at your card, memory and drive."), 18, false, Ink.Muted, In, 152); return; }
            int warns = 0;
            foreach (Check c in checks) if (c.Mark == Grade.Warn) warns++;
            Write(g, (warns == 0 ? T.S("Rien ne freine le jeu", "Nothing holds the game back") : warns == 1 ? T.S("Un point à corriger", "One thing to fix") : warns + T.S(" points à corriger", " things to fix")) + T.S(", vérifié à ", ", checked at ") + checkedAt.ToString("HH:mm", CultureInfo.InvariantCulture),
                18, true, warns == 0 ? Ink.Ice : Ink.Ember, In, 152);
            float y = 190;
            foreach (Check c in checks)
            {
                Line(g, In, y, Out, 34);
                Color tone = c.Mark == Grade.Good ? Ink.Ice : c.Mark == Grade.Warn ? Ink.Ember : Ink.Faint;
                Dot(g, tone, In + 2, y + 13);
                Write(g, c.Name, 17, true, Ink.Text, In + 26, y + 11);
                float x = In + 230;
                Write(g, Cut(g, c.Says, Ink.Font(17, false), Out - x), 17, false, c.Mark == Grade.Warn ? Ink.Ember : Ink.Text, x, y + 11);
                if (c.Fix.Length > 0) Write(g, Cut(g, c.Fix, Ink.Font(15, false), Out - x), 15, false, Ink.Muted, x, y + 33);
                y += 56;
            }
            Line(g, In, y, Out, 34);
        }

        // ---- une session en detail

        Session opened;
        Curve curve;

        void Open(Session s)
        {
            opened = s;
            curve = null;
            try { curve = history.Curve(s); } catch (Exception x) { Oops(x); }
            arrival = engine.Animate ? 0 : 1;
            page = seen = "sessions";
            Sound.Play("page");
        }

        static string Clock(int seconds) { return seconds < 3600 ? (seconds / 60) + " min" : (seconds / 3600) + " h " + (seconds / 60 % 60).ToString("00", CultureInfo.InvariantCulture); }

        void Detail(Graphics g)
        {
            Session s = opened;
            string date = When(s.Start);
            Title(g, char.ToUpper(date[0], CultureInfo.CurrentCulture) + date.Substring(1), 46, Ink.Text, In, 88);
            Small(g, "back", T.S("Toutes les sessions", "All sessions"), new RectangleF(Out - 180, 98, 180, 38), delegate { opened = null; arrival = engine.Animate ? 0 : 1; Sound.Play("page"); });
            int at = history.All.IndexOf(s);
            if (at > 0) Small(g, "older", "‹", new RectangleF(Out - 276, 98, 40, 38), delegate { Open(history.All[at - 1]); });
            if (at >= 0 && at < history.All.Count - 1) Small(g, "newer", "›", new RectangleF(Out - 228, 98, 40, 38), delegate { Open(history.All[at + 1]); });

            float x = Figure(g, Span(s.Seconds), T.S("en jeu", "played"), In, 152);
            x = Figure(g, Whole(s.Fps), T.S("FPS réels", "real FPS"), x, 152);
            x = Figure(g, Whole(s.Low), T.S("dans les pires moments", "in the worst moments"), x, 152);
            x = Figure(g, s.Cuts.ToString(CultureInfo.CurrentCulture), T.S("coupures", "stutters"), x, 152);
            if (curve != null && curve.Longest > 0) x = Figure(g, (curve.Longest / 1000.0).ToString("0.0#", CultureInfo.CurrentCulture) + " s", T.S("la plus longue", "the longest"), x, 152);
            if (s.RamMin > 0) Figure(g, Gb(s.RamMin / 1024.0), T.S("RAM mini", "lowest RAM"), x, 152);

            var r = new RectangleF(In, 258, Out - In - 30, 170);
            if (curve == null)
                Write(g, T.S("Pas de graphique : le journal de cette session n'est plus là.", "No graph: this session's log is gone."), 17, false, Ink.Muted, In, 300);
            else Plot(g, r);

            float y = 518;
            int from, count;
            var lines = new List<string>();
            if (curve != null && curve.Worst(out from, out count))
                lines.Add(T.S("Le plus de coupures entre ", "Most stutters between ") + Clock(from) + T.S(" et ", " and ") + Clock(Math.Min(from + 600, s.Seconds)) + T.S(" de jeu : ", " of play: ") + count + T.S(" sur ", " of ") + s.Cuts + ".");
            else if (curve != null && s.Cuts > 0) lines.Add(T.S("Les coupures sont réparties sur toute la session.", "Stutters are spread over the whole session."));
            Session before = null;
            for (int i = at - 1; i >= 0 && before == null; i--) if (history.All[i].Seconds >= 600) before = history.All[i];
            string than = s.Against(before);
            if (than.Length > 0) lines.Add(than + ".");
            string done = Finished(s, at);
            if (done.Length > 0) lines.Add(T.S("Missions : ", "Missions: ") + done + ".");
            foreach (string line in lines) { Write(g, Cut(g, line, Ink.Font(17, false), Out - In), 17, false, Ink.Text, In, y); y += 28; }
            Write(g, T.S("Moteur ", "Engine ") + (s.Motor.Length == 0 ? "-" : s.Motor) + T.S(", profil ", ", profile ") + Engine.Find(s.Profile).Name + ", Cryonix " + s.Version, 15, false, Ink.Faint, In, 658);
        }

        /// Les missions sauvegardees pendant cette session.
        string Finished(Session s, int at)
        {
            DateTime until = at >= 0 && at < history.All.Count - 1 ? history.All[at + 1].Start : DateTime.MaxValue;
            if (!Monitor.TryEnter(story)) return "";
            try
            {
                var names = new List<string>();
                foreach (Mission m in story.All) if (m.At >= s.Start && m.At < until) names.Add(m.Name);
                return string.Join(", ", names.ToArray());
            }
            finally { Monitor.Exit(story); }
        }

        void Plot(Graphics g, RectangleF r)
        {
            float[] v = curve.Fps;
            float most = 34;
            foreach (float f in v) most = Math.Max(most, Math.Min(f * 1.1f, 130));
            int total = v.Length * 5;
            for (int line = 10; line < most; line += most > 70 ? 30 : 10)
            {
                float ly = r.Bottom - r.Height * line / most;
                Line(g, r.X, ly, r.Right, 46);
                Write(g, line.ToString(CultureInfo.InvariantCulture), 13, false, Ink.Faint, r.Right + 8, ly - 8);
            }
            // Au plus un point tous les quatre pixels : la moyenne de ce qu'il couvre.
            int n = Math.Max(2, Math.Min(v.Length, (int)(r.Width / 4)));
            var top = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                int a = (int)((long)i * v.Length / n), b = Math.Max(a + 1, (int)((long)(i + 1) * v.Length / n));
                float sum = 0;
                for (int k = a; k < b; k++) sum += Math.Min(most, v[k]);
                top[i] = new PointF(r.X + r.Width * i / (n - 1), r.Bottom - r.Height * (sum / (b - a)) / most);
            }
            using (var area = new GraphicsPath())
            {
                area.AddLines(top);
                area.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
                area.CloseFigure();
                using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Color.FromArgb(110, Ink.Ice), Color.FromArgb(0, Ink.Ice), 90f)) g.FillPath(b, area);
            }
            using (var p = new Pen(Ink.Ice, 2f)) { p.LineJoin = LineJoin.Round; g.DrawLines(p, top); }

            // Les coupures, dessous : une barre par tranche de temps, plus haute quand il y en a plus.
            int slots = Math.Max(12, Math.Min(90, total / 60)), high = 1;
            var count = new int[slots];
            foreach (KeyValuePair<int, int> c in curve.Cuts) count[Math.Min(slots - 1, Math.Max(0, (int)((long)c.Key * slots / total)))]++;
            foreach (int c in count) high = Math.Max(high, c);
            float floor = r.Bottom + 44, wide = r.Width / slots;
            using (var b = new SolidBrush(Ink.Ember))
                for (int i = 0; i < slots; i++)
                    if (count[i] > 0) g.FillRectangle(b, r.X + i * wide + 1, floor - Math.Max(3, 34f * count[i] / Math.Max(4, high)), Math.Max(2, wide - 2), Math.Max(3, 34f * count[i] / Math.Max(4, high)));
            Line(g, r.X, floor, r.Right, 70);
            int every = 300;
            foreach (int e in new[] { 600, 1200, 1800, 3600, 7200 }) if (total / every > 8) every = e;
            for (int t = every; t < total - every / 3; t += every)
                Centre(g, Clock(t), Ink.Font(13, false), Ink.Faint, new RectangleF(r.X + r.Width * t / total - 40, floor + 6, 80, 14));
            string cuts = T.S("coupures", "stutters");
            RightOf(g, cuts, 14, true, Ink.Ember, r.Right, r.Y - 24);
            RightOf(g, "FPS", 14, true, Ink.Ice, r.Right - 78, r.Y - 24);
        }
    }
}
