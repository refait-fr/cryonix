// Cryonix : lanceur du moteur Vodka modifie pour les GeForce GTX 16.
// SPDX-License-Identifier: GPL-3.0-or-later
// Ecrit en C# 5 pour que le compilateur livre avec Windows suffise (csc.exe de .NET Framework 4).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Cryonix")]
[assembly: AssemblyProduct("Cryonix")]
[assembly: AssemblyDescription("Lanceur pour GeForce GTX 16")]
[assembly: AssemblyVersion("2.4.0.0")]
// Sans cette ligne, .NET imite la version 4.0 : il passe les variables LARP_* en minuscules.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.6.2")]

namespace Cryonix
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        /// Lance depuis le dossier parent, Cryonix se pose dans "app", a cote du moteur, et rend
        /// le chemin a ouvrir. Rien a faire quand il y est deja.
        public static string Place(string self)
        {
            string here = Path.GetDirectoryName(self), app = Path.Combine(here, "app");
            if (File.Exists(Path.Combine(here, "vodka.exe")) || !File.Exists(Path.Combine(app, "vodka.exe"))) return null;
            string target = Path.Combine(app, "Cryonix.exe");
            // Celui de "app" se met a jour tout seul : ne jamais le remplacer, il est peut-etre plus recent.
            if (!File.Exists(target)) File.Copy(self, target);
            return target;
        }

        /// PUBLIER-MISE-A-JOUR.cmd : signe ce Cryonix et les moteurs du dossier root, sans fenetre.
        /// Le script envoie ensuite outDir\\v<version> sur GitHub.
        static int Sign(string keyFile, string outDir, string root, string notes)
        {
            string trouble = Path.Combine(outDir, "erreur.txt");
            try
            {
                Directory.CreateDirectory(outDir);
                if (File.Exists(trouble)) File.Delete(trouble);
                // "@fichier" : la phrase vient d'un fichier, les accents passent mieux.
                if (notes.StartsWith("@")) notes = File.ReadAllText(notes.Substring(1), Encoding.UTF8).Trim();
                string dir = Updater.Publish(root, Application.ExecutablePath, keyFile, outDir, notes);
                if (!Updater.Verify(File.ReadAllBytes(Path.Combine(dir, "manifest.txt")), File.ReadAllText(Path.Combine(dir, "manifest.sig")), Updater.PublicKey))
                {
                    File.Delete(Path.Combine(outDir, "version.txt"));
                    throw new InvalidDataException("ce n'est pas la cle de Cryonix : personne n'accepterait cette version");
                }
                return 0;
            }
            catch (Exception x)
            {
                try { File.WriteAllText(trouble, x.Message); } catch (Exception) { }
                return 1;
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--selftest")
            {
                try { return SelfTest.Run(); }
                catch (Exception x) { Console.WriteLine(x); return 99; }
            }
            if (args.Length >= 4 && args[0] == "--signer") return Sign(args[1], args[2], args[3], args.Length > 4 ? args[4] : "");
            bool afterUpdate = args.Length > 0 && args[0] == "--apres-maj";
            try
            {
                string installed = Place(Application.ExecutablePath);
                if (installed != null)
                {
                    var go = new ProcessStartInfo(installed);
                    go.WorkingDirectory = Path.GetDirectoryName(installed);
                    go.UseShellExecute = false;
                    Process.Start(go);
                    return 0;
                }
            }
            catch (Exception)
            {
                MessageBox.Show(T.S("Ferme le jeu et l'ancien Cryonix, puis relance ce fichier.", "Close the game and the old Cryonix, then run this file again."), "Cryonix", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
            bool first;
            using (var one = new Mutex(true, "Cryonix.Launcher", out first))
            {
                // Apres une mise a jour, l'ancien Cryonix se ferme pendant que le nouveau demarre : on l'attend.
                if (!first && afterUpdate)
                    try { first = one.WaitOne(20000); } catch (AbandonedMutexException) { first = true; }
                if (!first) return 0;
                try { SetProcessDPIAware(); } catch (Exception) { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
            return 0;
        }
    }

    // ---------------------------------------------------------------- texte

    static class T
    {
        public static bool French = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";
        public static string S(string fr, string en) { return French ? fr : en; }
    }

    // ------------------------------------------------------------- fichiers

    /// Un fichier "cle = valeur" dont les lignes, commentaires et sections inconnus sont gardes.
    sealed class Ini
    {
        readonly List<string> lines = new List<string>();

        public static Ini Load(string path)
        {
            var ini = new Ini();
            if (File.Exists(path)) ini.lines.AddRange(File.ReadAllLines(path));
            return ini;
        }

        static string KeyOf(string line)
        {
            string t = line.Trim();
            if (t.Length == 0 || t[0] == ';' || t[0] == '#' || t[0] == '[') return null;
            int eq = t.IndexOf('=');
            return eq < 1 ? null : t.Substring(0, eq).Trim().ToLowerInvariant();
        }

        public string Get(string key, string fallback)
        {
            foreach (string line in lines)
                if (KeyOf(line) == key) return line.Substring(line.IndexOf('=') + 1).Trim();
            return fallback;
        }

        public void Set(string section, string key, string value)
        {
            string text = key + " = " + value;
            for (int i = 0; i < lines.Count; i++)
                if (KeyOf(lines[i]) == key) { lines[i] = text; return; }
            string head = "[" + section + "]";
            int at = lines.FindIndex(delegate(string l) { return l.Trim().Equals(head, StringComparison.OrdinalIgnoreCase); });
            if (at < 0)
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add("");
                lines.Add(head);
                at = lines.Count - 1;
            }
            lines.Insert(at + 1, text);
        }

        /// Retire une cle : le jeu reprend sa propre valeur.
        public void Remove(string key)
        {
            lines.RemoveAll(delegate(string l) { return KeyOf(l) == key; });
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string staged = path + ".new";
            File.WriteAllLines(staged, lines.ToArray(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(staged, path, path + ".bak");
            else File.Move(staged, path);
        }
    }

    // -------------------------------------------------------------- systeme

    static class Pc
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
        }
        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice found, uint flags);

        /// Memoire vive libre, en Go. Faux si Windows ne repond pas.
        public static bool Memory(out double free)
        {
            free = 0;
            try
            {
                var s = new MemoryStatus();
                s.Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
                if (!GlobalMemoryStatusEx(ref s)) return false;
                free = s.AvailPhys / 1073741824.0;
                return true;
            }
            catch (Exception) { return false; }
        }

        /// Ce que Windows peut encore reserver, RAM et fichier d'echange ensemble, en Go.
        public static bool Reserve(out double free)
        {
            free = 0;
            try
            {
                var s = new MemoryStatus();
                s.Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
                if (!GlobalMemoryStatusEx(ref s)) return false;
                free = s.AvailPage / 1073741824.0;
                return true;
            }
            catch (Exception) { return false; }
        }

        static readonly string[,] Known =
        {
            { "chrome", "Chrome" }, { "msedge", "Edge" }, { "firefox", "Firefox" }, { "brave", "Brave" }, { "opera", "Opera" },
            { "discord", "Discord" }, { "spotify", "Spotify" }, { "steam", "Steam" }, { "steamwebhelper", "Steam" },
            { "epicgameslauncher", "Epic Games" }, { "epicwebhelper", "Epic Games" }, { "obs64", "OBS" }, { "robloxstudiobeta", "Roblox Studio" },
            { "blender", "Blender" }, { "fl64", "FL Studio" }, { "ms-teams", "Teams" }, { "whatsapp", "WhatsApp" }, { "wallpaper64", "Wallpaper Engine" },
        };

        /// Les applis connues qui tiennent plus de 150 Mo, la plus lourde d'abord. Cryonix les nomme, il ne les ferme jamais.
        public static string Heavy(bool discordToo)
        {
            var seen = new List<KeyValuePair<string, long>>();
            foreach (Process p in Process.GetProcesses())
                using (p)
                {
                    try { seen.Add(new KeyValuePair<string, long>(p.ProcessName, p.PrivateMemorySize64)); } catch (Exception) { }
                }
            if (!discordToo) seen.RemoveAll(delegate(KeyValuePair<string, long> p) { return p.Key.Equals("discord", StringComparison.OrdinalIgnoreCase); });
            return Heavy(seen);
        }

        public static string Heavy(List<KeyValuePair<string, long>> seen)
        {
            var sum = new Dictionary<string, long>();
            foreach (KeyValuePair<string, long> p in seen)
                for (int i = 0; i < Known.GetLength(0); i++)
                    if (Known[i, 0].Equals(p.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        long old;
                        sum.TryGetValue(Known[i, 1], out old);
                        sum[Known[i, 1]] = old + p.Value;
                    }
            var list = new List<KeyValuePair<string, long>>(sum);
            list.RemoveAll(delegate(KeyValuePair<string, long> a) { return a.Value < 150L << 20; });
            list.Sort(delegate(KeyValuePair<string, long> a, KeyValuePair<string, long> b) { return b.Value.CompareTo(a.Value); });
            var text = new List<string>();
            foreach (KeyValuePair<string, long> a in list)
                if (text.Count < 3) text.Add(a.Key + " " + (a.Value / 1073741824.0).ToString("0.0", CultureInfo.CurrentCulture) + T.S(" Go", " GB"));
            return string.Join(", ", text.ToArray());
        }

        /// Les cartes graphiques reliees a un ecran.
        public static List<string> Cards()
        {
            var cards = new List<string>();
            try
            {
                for (uint i = 0; i < 16; i++)
                {
                    var d = new DisplayDevice();
                    d.Size = Marshal.SizeOf(typeof(DisplayDevice));
                    if (!EnumDisplayDevices(null, i, ref d, 0)) break;
                    if ((d.Flags & 1) != 0 && !cards.Contains(d.Text)) cards.Add(d.Text);
                }
            }
            catch (Exception) { }
            return cards;
        }

        /// Les GTX 16 annoncent DXR 1.0 : le moteur a besoin de 1.1, donc du mode sans ray tracing.
        public static bool IsGtx16(string card)
        {
            return Regex.IsMatch(card ?? "", @"\bGTX\s*16[356]0\b", RegexOptions.IgnoreCase);
        }

        public static bool IsRtx(string card)
        {
            return Regex.IsMatch(card ?? "", @"\bRTX\b", RegexOptions.IgnoreCase);
        }

        /// La famille d'une RTX, comme le lanceur de Vodka : "turing", "ampere", "ada", "blackwell", ou "".
        public static string Arch(string card)
        {
            string c = card ?? "";
            if (Regex.IsMatch(c, @"\bRTX\s*(2050|A\d{3,4})\b", RegexOptions.IgnoreCase)) return "ampere";
            if (Regex.IsMatch(c, @"\bRTX\s*20\d0\b|\bTITAN\s+RTX\b|\bQuadro\s+RTX\b", RegexOptions.IgnoreCase)) return "turing";
            if (Regex.IsMatch(c, @"\bRTX\s*30\d0\b", RegexOptions.IgnoreCase)) return "ampere";
            if (Regex.IsMatch(c, @"\bRTX\s*40\d0\b", RegexOptions.IgnoreCase)) return "ada";
            if (Regex.IsMatch(c, @"\bRTX\s*50\d0\b", RegexOptions.IgnoreCase)) return "blackwell";
            return "";
        }

        /// La carte pour le jeu : une GTX 16 d'abord (son mode change tout), sinon une RTX, sinon la premiere.
        public static string Pick(List<string> cards)
        {
            string pick = "";
            foreach (string c in cards)
                if (pick.Length == 0 || IsGtx16(c) || (IsRtx(c) && !IsGtx16(pick) && !IsRtx(pick))) pick = c;
            return pick;
        }
    }

    // --------------------------------------------------------------- moteur

    sealed class Profile
    {
        public string Id, Name, About, DynLod;
        /// Memoire visee pour les textures et les modeles charges en route, en Mo. 0 : le moteur choisit.
        public int StreamMb;
        public string[,] Settings;
        /// Sur une RTX (8 Go le plus souvent), les textures a la place de celles des GTX 16.
        public string RtxTextures;
        /// Sur une RTX : le detail automatique et le decor. Le DLSS et une carte plus forte laissent plus de marge.
        public string RtxDynLod, RtxDraw, RtxCrowd;
    }

    sealed class Engine
    {
        public const string Version = "2.8.4";
        public const string GameExe = "game_scarlett_master.exe";
        const string Title = "7952987A";

        public readonly string Root;
        public string GameDir = "";
        public string ProfileId = "equilibre";
        public bool AutoDetail = true, FrameGen = true, ShowFps, StayOpen, Sharp, Lab, Next, Trial90, Discord;
        /// Les contenus que le joueur a achetes sur son compte Xbox. Coupes tant qu'il ne les declare pas.
        public bool Ultimate, VicePack;
        /// La lumiere des lampes dans l'air, qui remplit les pieces de fumee sur GTX 16 : enlevee, sauf demande.
        public bool ClearAir = true;
        /// Seuls les shaders deja utilises sont prets au lancement ; les autres se font en jouant, donc avec des saccades.
        public bool Quick;
        /// Cherche une nouvelle version de Cryonix au demarrage (GitHub, signee).
        public bool AutoUpdate = true;
        /// 0.9.0 : filtrage anisotrope 16x, pour les routes et les sols vus de biais.
        public bool Aniso = true;
        /// Essai : les images du x2 faites par MVFG (larp-more-better) a la place du FSR. Se change pendant le jeu avec F4.
        public bool LightFg;
        public string FgFile { get { return Path.Combine(Shots, "generateur.ini"); } }
        /// Seulement ou le x2 vient du FSR, et avec un moteur qui connait le reglage.
        public bool CanLightFg
        {
            get
            {
                string arch = Pc.Arch(Card);
                return In90 && FrameGen && !(Rtx && (InInt8 || arch == "ada" || arch == "blackwell")) && Knows(Exe090, "LARP_FG_PICK_FILE");
            }
        }
        public void TellFg()
        {
            try
            {
                Directory.CreateDirectory(Shots);
                File.WriteAllText(FgFile, "generator = " + (LightFg ? "mvfg" : "fsr") + "\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        /// Essai : un lecteur de textures de plus sur un processeur de 12 threads ou moins.
        public bool Loader3;
        /// Essai (VIctory-GTX1060-ES) : les routes, batiments et voitures gardent leur memoire, seules les textures sont reduites.
        public bool KeepWorld;
        public bool Animate = true, Sounds = true;
        /// Le numero public de l'application creee sur le site de Discord. Ce n'est pas un mot de passe.
        public string DiscordId = "";
        /// Le nom de la derniere mission sur Discord : coupe d'abord, car il peut gacher l'histoire a ses amis.
        public bool DiscordMission;
        /// "auto", "on" ou "off" : le mode pour les cartes sans DXR 1.1.
        public string Gtx16 = "auto";
        public string Card = "";
        string applied = "";

        public Engine(string root)
        {
            Root = root;
            Card = Pc.Pick(Pc.Cards());
            Ini ini = Ini.Load(ConfigFile);
            GameDir = ini.Get("game_dir", "");
            ProfileId = Find(ini.Get("profile", "equilibre")).Id;
            AutoDetail = ini.Get("auto_detail", "on") == "on";
            FrameGen = ini.Get("frame_generation", "on") == "on";
            ShowFps = ini.Get("show_fps", "off") == "on";
            Animate = ini.Get("animations", "on") == "on";
            Sounds = ini.Get("sons", "on") == "on";
            Ultimate = ini.Get("achat_ultimate", "off") == "on";
            VicePack = ini.Get("achat_pack_vice_city", "off") == "on";
            ClearAir = ini.Get("sans_fumee", "on") == "on";
            DiscordId = Presence.IdIn(ini.Get("discord_id", ""));
            Discord = ini.Get("discord", "off") == "on" && DiscordId.Length > 0;
            Quick = ini.Get("lancement_rapide", "off") == "on";
            AutoUpdate = ini.Get("maj_auto", "on") == "on";
            LightFg = ini.Get("images_legeres", "off") == "on";
            KeepWorld = ini.Get("monde_complet", "off") == "on";
            Loader3 = ini.Get("lecteur_de_plus", "off") == "on";
            Aniso = ini.Get("filtrage_16x", "on") == "on";
            DiscordMission = ini.Get("discord_mission", "off") == "on";
            Gtx16 = ini.Get("gtx16_mode", "auto");
            StayOpen = ini.Get("stay_open", "off") == "on";
            Sharp = ini.Get("sharp", "off") == "on";
            Lab = ini.Get("lab", "off") == "on";
            Next = ini.Get("moteur_081", "off") == "on";
            Trial90 = ini.Get("moteur_090", "on") == "on";
            Int8 = ini.Get("dlss_int8", "off") == "on";
            applied = ini.Get("applied", "");
            if (GameDir.Length == 0) GameDir = FromVodka();
        }

        public string Exe { get { return Path.Combine(Root, "vodka.exe"); } }
        /// Le moteur eprouve, jamais remplace, et celui a l'essai. vodka.exe est la copie de l'un des deux.
        public string Stable { get { return Path.Combine(Root, "vodka-stable.exe"); } }
        public string Trial { get { return Path.Combine(Root, "vodka-essai.exe"); } }
        public bool HasTrial { get { return File.Exists(Trial) && File.Exists(Stable); } }
        /// Le moteur qui cherche la cause de la fumee : jamais pose a la place des deux autres.
        public string LabExe { get { return Path.Combine(Root, "vodka-fumee.exe"); } }
        public bool HasLab { get { return File.Exists(LabExe) && HasTrial; } }
        public bool InLab { get { return Lab && HasLab && !InNext; } }
        /// La base 0.8.1 adaptee, a l'essai : son moteur et son cache sont a part, rien n'est melange.
        public string Exe081 { get { return Path.Combine(Root, "vodka-081.exe"); } }
        public bool HasNext { get { return File.Exists(Exe081) && File.Exists(Stable); } }
        /// La 0.9.0, a l'essai a cote de la 0.8.1 : elle refuse les shaders de remplacement d'avant, donc elle a les siens.
        public string Exe090 { get { return Path.Combine(Root, "vodka-090.exe"); } }
        public string Pack090 { get { return Path.Combine(Root, "shader-replace-090"); } }
        public bool Has90 { get { return File.Exists(Exe090) && File.Exists(Stable); } }
        public bool In90 { get { return Trial90 && Has90; } }
        public string NextExe { get { return In90 ? Exe090 : Exe081; } }
        /// Un moteur recent et adapte : la 0.9.0 ou la 0.8.1.
        public bool InNext { get { return In90 || (Next && HasNext); } }
        /// Pour les sessions : quel moteur a tourne.
        public string Motor { get { return In90 ? "0.9.0" : InNext ? "0.8.1" : "0.7.5"; } }
        /// Lu par ce moteur deux fois par seconde pendant le jeu.
        public string RanFile { get { return Path.Combine(Root, "logs", "programmes.ran"); } }
        public string LabFile { get { return Path.Combine(Root, "fumee-test.ini"); } }
        /// Lu par le moteur 0.8.1 cinq fois par seconde pendant le jeu.
        public string AirFile { get { return Path.Combine(Root, "captures", "air.ini"); } }
        /// Seul un moteur qui connait ce reglage le recoit : un autre referait tous ses shaders a cause d'un nom inconnu.
        public bool CanClearAir { get { return InNext && SoftRt && Knows(NextExe, "LARP_LAMP_AIR_FILE"); } }
        string known = "";
        readonly Dictionary<string, bool> knows = new Dictionary<string, bool>();
        bool Knows(string exe, string word)
        {
            try
            {
                var file = new FileInfo(exe);
                string key = file.FullName + file.Length + file.LastWriteTimeUtc.Ticks;
                bool before;
                if (key != known) knows.Clear();
                if (knows.TryGetValue(word, out before)) return before;
                byte[] all = File.ReadAllBytes(exe), want = Encoding.ASCII.GetBytes(word);
                bool found = false;
                for (int i = Array.IndexOf(all, want[0]); i >= 0 && i + want.Length <= all.Length && !found; i = Array.IndexOf(all, want[0], i + 1))
                {
                    int k = 1;
                    while (k < want.Length && all[i + k] == want[k]) k++;
                    found = k == want.Length;
                }
                knows[word] = found;
                known = key;
                return found;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        /// list : un nombre neuf demande au moteur la liste des lampes du moment.
        public void TellAir(uint list)
        {
            try
            {
                Directory.CreateDirectory(Shots);
                File.WriteAllText(AirFile, "lamps = " + (ClearAir ? "off" : "on") + "\nlist = " + list.ToString(CultureInfo.InvariantCulture) + "\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        public string Data { get { return Path.Combine(Root, "data"); } }
        public string Cache { get { return Path.Combine(Root, In90 ? "cache-090" : InNext ? "cache-081" : "cache"); } }
        public string Saves { get { return Path.Combine(Data, Title, "saves"); } }
        public string SettingsFile { get { return Path.Combine(Data, Title, "settings.ini"); } }
        public string Log { get { return Path.Combine(Root, "logs", "cryonix.log"); } }
        public string Shots { get { return Path.Combine(Root, "captures"); } }
        public string Copies { get { return Path.Combine(Root, "copies-sauvegardes"); } }
        string ConfigFile { get { return Path.Combine(Root, "cryonix.ini"); } }

        public bool SoftRt { get { return Gtx16 == "on" || (Gtx16 != "off" && Pc.IsGtx16(Card)); } }
        /// Une RTX sans le mode GTX 16 : DLSS et vrai ray tracing, comme le Vodka d'origine.
        public bool Rtx { get { return !SoftRt && Pc.IsRtx(Card); } }
        /// RTX 20/30 : le DLSS en INT8 et sa generation d'images, d'un paquet non officiel (dlssg_sm86).
        /// Coupe d'abord. Il change l'identite des shaders : les activer ou les couper les refait.
        public bool Int8;
        public string Int8Dir { get { return Path.Combine(Root, "dlss-int8"); } }
        public bool CanInt8
        {
            get
            {
                string arch = Pc.Arch(Card);
                return Rtx && (arch == "turing" || arch == "ampere")
                    && File.Exists(Path.Combine(Int8Dir, "dlssg_sm86.dll"))
                    && File.Exists(Path.Combine(Int8Dir, "dlssg_sm86", "backend", "sm86_backend.dll"))
                    && File.Exists(Path.Combine(Root, "streamline", "sl.interposer.dll"));
            }
        }
        public bool InInt8 { get { return Int8 && CanInt8; } }
        public bool GameFound { get { return GameDir.Length > 0 && File.Exists(Path.Combine(GameDir, GameExe)); } }

        /// Le dossier du jeu deja choisi dans le lanceur de Vodka, s'il est a cote.
        string FromVodka()
        {
            try
            {
                string file = Path.Combine(Root, "launcher-config.json");
                if (!File.Exists(file)) return "";
                Match m = Regex.Match(File.ReadAllText(file), "\"gameDir\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                return m.Success ? Regex.Unescape(m.Groups[1].Value) : "";
            }
            catch (Exception) { return ""; }
        }

        public static readonly Profile[] Profiles =
        {
            new Profile
            {
                Id = "fluide", DynLod = "24,28,0.5,0.7", StreamMb = 1000, RtxTextures = "2 levels down", RtxDynLod = "36,42,0.5,0.85", RtxDraw = "80%", RtxCrowd = "65%",
                Name = T.S("Fluide", "Smooth"),
                About = T.S("Le plus de FPS. Moins de monde et de détails au loin.", "Highest FPS. Fewer people and less distant detail."),
                Settings = new[,]
                {
                    { "picture", "upscaler_mode", "performance" }, { "picture", "draw_scale", "60%" },
                    { "picture", "crowd_density", "50%" }, { "picture", "traffic_density", "50%" },
                    { "picture", "texture_detail", "2 levels down" },
                },
            },
            new Profile
            {
                Id = "equilibre", DynLod = "20,24,0.5,0.85", StreamMb = 1200, RtxTextures = "1 level down", RtxDynLod = "28,33,0.6,1.0", RtxDraw = "100%", RtxCrowd = "100%",
                Name = T.S("Équilibré", "Balanced"),
                About = T.S("Image nette, FPS stables. Le profil conseillé.", "Clean image, steady FPS. The recommended profile."),
                Settings = new[,]
                {
                    { "picture", "upscaler_mode", "quality" }, { "picture", "draw_scale", "80%" },
                    { "picture", "crowd_density", "65%" }, { "picture", "traffic_density", "65%" },
                    { "picture", "texture_detail", "2 levels down" },
                },
            },
            new Profile
            {
                Id = "beau", DynLod = "17,21,0.6,1.0", RtxTextures = "full", RtxDynLod = "24,28,0.7,1.0", RtxDraw = "100%", RtxCrowd = "100%",
                Name = T.S("Beau", "Pretty"),
                About = T.S("Ville pleine et détails au loin. Les FPS baissent.", "Full city and distant detail. FPS will drop."),
                Settings = new[,]
                {
                    { "picture", "upscaler_mode", "quality" }, { "picture", "draw_scale", "100%" },
                    { "picture", "crowd_density", "100%" }, { "picture", "traffic_density", "100%" },
                    { "picture", "texture_detail", "1 level down" },
                },
            },
        };

        /// Les valeurs qui marchent sur GTX 16, communes aux trois profils. Les ombres du soleil
        /// restent a la valeur du jeu : sur Bas, l'image devient blanche sur ces cartes.
        static readonly string[,] Common =
        {
            { "picture", "upscaler", "xess" }, { "picture", "motion_blur", "off" },
            { "picture", "heat_haze", "off" },
            { "untested", "global_illumination_quality", "medium" },
            { "untested", "rt_directional_shadows", "low" }, { "untested", "rt_local_shadows", "low" },
            { "untested", "rt_dynamic_shadows", "off" }, { "untested", "rt_lod_light_shadows", "off" },
            { "untested", "bvh_quality", "low" },
            { "untested", "directional_screen_space_shadow_quality", "0" },
            { "untested", "local_shadow_quality", "low" }, { "untested", "shadow_soft_shadows", "low" },
            { "untested", "shadow_grass_shadows", "low" }, { "untested", "shadow_long_shadows", "off" },
            { "untested", "shadow_particle_shadows", "off" }, { "untested", "shadow_alpha_tinted_shadows", "off" },
            { "untested", "shadow_alpha_shadow_quality", "low" },
            { "untested", "reflection_quality", "low" }, { "untested", "water_quality", "low" },
            { "untested", "water_simulation_quality", "low" },
            { "untested", "volumetrics_lighting_quality", "low" },
        };

        /// Sur RTX : le DLSS pour l'image, le reste du ray tracing a la valeur du jeu (profil Series S).
        /// La Ray Reconstruction coute cher sur RTX 20/30 : coupee, F10 la remet.
        static readonly string[,] RtxCommon =
        {
            { "picture", "upscaler", "dlss" }, { "picture", "motion_blur", "off" },
            { "picture", "heat_haze", "off" }, { "picture", "ray_reconstruction", "off" },
        };

        public static Profile Find(string id)
        {
            foreach (Profile p in Profiles) if (p.Id == id) return p;
            return Profiles[1];
        }

        public void Save()
        {
            Ini ini = Ini.Load(ConfigFile);
            ini.Set("cryonix", "game_dir", GameDir);
            ini.Set("cryonix", "profile", ProfileId);
            ini.Set("cryonix", "auto_detail", AutoDetail ? "on" : "off");
            ini.Set("cryonix", "frame_generation", FrameGen ? "on" : "off");
            ini.Set("cryonix", "show_fps", ShowFps ? "on" : "off");
            ini.Set("cryonix", "animations", Animate ? "on" : "off");
            ini.Set("cryonix", "sons", Sounds ? "on" : "off");
            ini.Set("cryonix", "achat_ultimate", Ultimate ? "on" : "off");
            ini.Set("cryonix", "achat_pack_vice_city", VicePack ? "on" : "off");
            ini.Set("cryonix", "sans_fumee", ClearAir ? "on" : "off");
            ini.Set("cryonix", "discord", Discord ? "on" : "off");
            ini.Set("cryonix", "discord_id", DiscordId);
            ini.Set("cryonix", "lancement_rapide", Quick ? "on" : "off");
            ini.Set("cryonix", "maj_auto", AutoUpdate ? "on" : "off");
            ini.Set("cryonix", "images_legeres", LightFg ? "on" : "off");
            ini.Set("cryonix", "monde_complet", KeepWorld ? "on" : "off");
            ini.Set("cryonix", "lecteur_de_plus", Loader3 ? "on" : "off");
            ini.Set("cryonix", "filtrage_16x", Aniso ? "on" : "off");
            ini.Set("cryonix", "discord_mission", DiscordMission ? "on" : "off");
            ini.Set("cryonix", "gtx16_mode", Gtx16);
            ini.Set("cryonix", "stay_open", StayOpen ? "on" : "off");
            ini.Set("cryonix", "sharp", Sharp ? "on" : "off");
            ini.Set("cryonix", "lab", Lab ? "on" : "off");
            ini.Set("cryonix", "moteur_081", Next ? "on" : "off");
            ini.Set("cryonix", "moteur_090", Trial90 ? "on" : "off");
            ini.Set("cryonix", "dlss_int8", Int8 ? "on" : "off");
            ini.Set("cryonix", "applied", applied);
            ini.Save(ConfigFile);
        }

        /// GTX 16 : le moteur sait rendre le contraste et les couleurs de la console.
        bool LooksConsole { get { return SoftRt && In90 && Knows(Exe090, "LARP_CONSOLE_LOOK"); } }
        /// Profil Equilibre : 20 images reelles, 40 affichees, regulieres plutot que de 15 a 26.
        bool Steady { get { return LooksConsole && FrameGen && ProfileId == "equilibre"; } }

        void SetConsole(Ini ini)
        {
            ini.Set("picture", "console_look", "100%");
            if (Steady) ini.Set("picture", "frame_rate", "20"); else ini.Remove("frame_rate");
        }

        /// Ecrit le profil dans les reglages du jeu, seulement quand il a change : ce qui est
        /// modifie en jeu avec F10 reste donc en place d'un lancement a l'autre.
        public void ApplyProfile()
        {
            string want = ProfileId + (SoftRt ? "+gtx16" : "") + (Rtx ? (InInt8 ? "+rtx8b" : "+rtxb") : "") + (FrameGen ? "+fg" : ""), old = want;
            if (LooksConsole) want += "+console";
            if (want == applied && File.Exists(SettingsFile)) return;
            Ini ini = Ini.Load(SettingsFile);
            if (old == applied && File.Exists(SettingsFile))
            {
                // Le profil est deja la : seul le rendu console s'ajoute, les choix faits avec F10 restent.
                SetConsole(ini);
                ini.Save(SettingsFile);
                applied = want;
                Save();
                return;
            }
            if (SoftRt)
            {
                for (int i = 0; i < Common.GetLength(0); i++) ini.Set(Common[i, 0], Common[i, 1], Common[i, 2]);
                ini.Remove("directional_shadow_quality");
            }
            if (Rtx)
                for (int i = 0; i < RtxCommon.GetLength(0); i++) ini.Set(RtxCommon[i, 0], RtxCommon[i, 1], RtxCommon[i, 2]);
            string[,] own = Find(ProfileId).Settings;
            for (int i = 0; i < own.GetLength(0); i++) ini.Set(own[i, 0], own[i, 1], own[i, 2]);
            if (Rtx)
            {
                ini.Set("picture", "texture_detail", Find(ProfileId).RtxTextures);
                ini.Set("picture", "draw_scale", Find(ProfileId).RtxDraw);
                ini.Set("picture", "crowd_density", Find(ProfileId).RtxCrowd);
                ini.Set("picture", "traffic_density", Find(ProfileId).RtxCrowd);
                // RTX 20/30 : pas de generation d'images DLSS sans le paquet INT8, donc FSR. RTX 40/50 : celle de DLSS.
                string arch = Pc.Arch(Card);
                ini.Set("picture", "frame_generator", InInt8 || arch == "ada" || arch == "blackwell" ? "dlss" : "fsr");
            }
            ini.Set("picture", "frame_generation", FrameGen ? "2x" : "off");
            if (LooksConsole) SetConsole(ini); else if (applied.EndsWith("+console")) ini.Remove("frame_rate");
            ini.Save(SettingsFile);
            applied = want;
            Save();
        }

        /// Pose le moteur choisi a la place de vodka.exe, seulement s'il n'y est pas deja.
        public void UseEngine()
        {
            if (!HasTrial && !InNext) return;
            if (InNext) KeepData(In90 ? "-avant-090" : "-avant-081");
            if (In90) { Unpack90(); WarmCache(); }
            if (CanClearAir) TellAir(0);
            if (CanLightFg) TellFg();
            var want = new FileInfo(InNext ? NextExe : InLab ? LabExe : Sharp && HasTrial ? Trial : Stable);
            var now = new FileInfo(Exe);
            if (!now.Exists || now.Length != want.Length || now.LastWriteTimeUtc != want.LastWriteTimeUtc) File.Copy(want.FullName, Exe, true);
            if (InLab) File.WriteAllText(LabFile, Haze.Nothing);
            if (!Sharp && !InNext) return;
            // Une premiere valeur seulement : ensuite, celle choisie en jeu avec F10 reste.
            Ini ini = Ini.Load(SettingsFile);
            if (In90 && ini.Get("anisotropic_filtering", "") != (Aniso ? "on" : "off"))
            {
                ini.Set("picture", "anisotropic_filtering", Aniso ? "on" : "off");
                ini.Save(SettingsFile);
            }
            if (ini.Get("upscaler_sharpening", "").Length > 0) return;
            ini.Set("picture", "upscaler_sharpening", "0.4");
            ini.Save(SettingsFile);
        }

        /// Les shaders de remplacement de Vodka 0.9.0, ranges dans Cryonix.exe : poses s'ils manquent.
        void Unpack90()
        {
            if (Directory.Exists(Pack090)) return;
            string staged = Pack090 + ".part";
            if (Directory.Exists(staged)) Directory.Delete(staged, true);
            using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("shaders-090.bin"))
            using (var plain = new System.IO.Compression.DeflateStream(s, System.IO.Compression.CompressionMode.Decompress))
            using (var r = new BinaryReader(plain, Encoding.UTF8))
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    string to = Path.Combine(staged, r.ReadString().Replace('/', Path.DirectorySeparatorChar));
                    int size = r.ReadInt32();
                    byte[] data = r.ReadBytes(size);
                    if (data.Length != size) throw new InvalidDataException("shaders 0.9.0 incomplets");
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.WriteAllBytes(to, data);
                }
            Directory.Move(staged, Pack090);
        }

        /// La 0.9.0 reprend les shaders de la 0.8.1 qui n'ont pas change. Une copie : le cache de la 0.8.1 n'est pas touche.
        /// Sans les textures (dstorage, plusieurs Go), qu'elle refait en jouant.
        void WarmCache()
        {
            string from = Path.Combine(Root, "cache-081"), to = Path.Combine(Root, "cache-090"), staged = to + ".part";
            if (Directory.Exists(to) || !Directory.Exists(from)) return;
            try
            {
                if (Directory.Exists(staged)) Directory.Delete(staged, true);
                Directory.CreateDirectory(staged);
                foreach (string part in new[] { "pipelines", "shaders", "images" })
                    if (Directory.Exists(Path.Combine(from, part))) CopyTree(Path.Combine(from, part), Path.Combine(staged, part));
                Directory.Move(staged, to);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// Une seule fois, avant le premier lancement d'un nouveau moteur : une copie des sauvegardes et des reglages.
        void KeepData(string suffix)
        {
            string kept = Data + suffix, staged = kept + ".part";
            if (Directory.Exists(kept) || !Directory.Exists(Data)) return;
            if (Directory.Exists(staged)) Directory.Delete(staged, true);
            CopyTree(Data, staged);
            Directory.Move(staged, kept);
        }

        /// Avant chaque partie : une copie des sauvegardes. Les dix dernieres sont gardees.
        public void CopySaves()
        {
            if (!Directory.Exists(Saves)) return;
            string all = Copies, to = Path.Combine(all, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
            if (Directory.Exists(to)) return;
            CopyTree(Saves, to + ".part");
            Directory.Move(to + ".part", to);
            var old = new List<string>(Directory.GetDirectories(all));
            old.RemoveAll(delegate(string d) { return !Regex.IsMatch(Path.GetFileName(d), @"^\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d$"); });
            old.Sort(StringComparer.Ordinal);
            for (int i = 0; i < old.Count - 10; i++) Directory.Delete(old[i], true);
        }

        /// Au premier lancement, reprend les sauvegardes et reglages de Vodka. Les originaux restent en place.
        public bool ImportVodka(string from)
        {
            if (Directory.Exists(Path.Combine(Data, Title)) || !Directory.Exists(Path.Combine(from, Title))) return false;
            string staged = Data + ".import";
            if (Directory.Exists(staged)) Directory.Delete(staged, true);
            CopyTree(from, staged);
            if (Directory.Exists(Data))
            {
                CopyTree(Data, staged);
                Directory.Move(Data, Data + ".avant-" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
            }
            Directory.Move(staged, Data);
            return true;
        }

        public static string VodkaData
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "app.skuza.vodka", "data"); }
        }

        internal static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
        }

        public ProcessStartInfo Command(bool prepare)
        {
            var info = new ProcessStartInfo(Exe);
            info.WorkingDirectory = Root;
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = info.RedirectStandardError = true;
            info.StandardOutputEncoding = info.StandardErrorEncoding = Encoding.UTF8;
            info.Arguments = prepare
                ? "prepare-shaders " + Quote(GameDir) + " --pipelines" + (InNext ? " --console series-s" : "")
                : "run " + Quote(Path.Combine(GameDir, GameExe)) + " --execute --console series-s" + Budget + " -- -skipToIIS";

            var env = info.EnvironmentVariables;
            var old = new List<string>();
            foreach (string key in env.Keys) if (key.StartsWith("larp_", StringComparison.OrdinalIgnoreCase)) old.Add(key);
            foreach (string key in old) env.Remove(key);
            env["NO_COLOR"] = "1";
            env["LARP_LOG"] = "info";
            env["LARP_GAME_DIR"] = GameDir;
            env["LARP_CACHE_DIR"] = Cache;
            env["LARP_DATA_DIR"] = Data;
            env["LARP_SHADER_REPLACE"] = In90 ? Pack090 : Path.Combine(Root, "shader-replace");
            if (SoftRt)
            {
                env["LARP_SOFT_RT"] = "1";
                env["LARP_SOFT_RT_MISS"] = "1";
                env["LARP_RDNA1_AMBIENT"] = "0.85";
                env["LARP_RDNA1_AMBIENT_SHADE"] = "0.85,0.35";
                env["LARP_RDNA1_AMBIENT_REFLECT"] = "1.0";
            }
            // Dans l'identite des shaders : la preparation doit la recevoir aussi.
            if (InInt8) env["LARP_DLSS_INT8"] = "m-int8";
            if (prepare) return info;

            env["LARP_DLSS_PATH"] = Path.Combine(Root, "dlss");
            env["LARP_FSR_PATH"] = Path.Combine(Root, "fsr");
            env["LARP_XESS_PATH"] = Path.Combine(Root, "xess");
            string streamline = Path.Combine(Root, "streamline");
            if (!SoftRt && File.Exists(Path.Combine(streamline, "sl.interposer.dll"))) env["LARP_STREAMLINE_DIR"] = streamline;
            // Comme le lanceur de Vodka : le paquet fait aussi la generation d'images DLSS, sans le MFG Unlocker.
            if (InInt8)
            {
                env["LARP_DLSS_INT8_DIR"] = Int8Dir;
                env["LARP_DLSS_INT8_FG"] = "1";
            }
            foreach (string dir in new[] { GameDir, Path.Combine(Data, Title), Data, Root })
            {
                string bindings = Path.Combine(dir, "bindings.ini");
                if (File.Exists(bindings)) { env["LARP_MNK_BINDINGS"] = bindings; break; }
            }
            if (InLab)
            {
                env["LARP_HAZE_LAB"] = LabFile;
                env["LARP_HAZE_LIST"] = Path.Combine(Root, "logs", "programmes.txt");
            }
            if (CanClearAir) env["LARP_LAMP_AIR_FILE"] = AirFile;
            if (CanLightFg) env["LARP_FG_PICK_FILE"] = FgFile;
            env["LARP_RT"] = "hardware";
            env["LARP_ULTRAWIDE"] = "0";
            env["LARP_LAZY_PIPELINES"] = Quick ? "1" : "0";
            // Le compteur Cristal, le panneau Givre et le menu F10 aux couleurs de Cryonix.
            bool dressed = InNext && Knows(NextExe, "LARP_OVERLAY_STYLE");
            if (dressed)
            {
                env["LARP_OVERLAY_STYLE"] = "cryonix";
                env["LARP_OVERLAY_THEME"] = "cryonix";
                env["LARP_OVERLAY_LANG"] = T.French ? "fr" : "en";
            }
            env["LARP_PERF_OVERLAY"] = !ShowFps ? "0" : dressed ? "mini" : "1";
            if (Ultimate || VicePack) env["LARP_OWNED"] = (Ultimate ? "9PN4LLBR8RCH" : "") + (Ultimate && VicePack ? "," : "") + (VicePack ? "9PLVSSH8849X" : "");
            if (AutoDetail) env["LARP_DYN_LOD"] = Rtx ? Find(ProfileId).RtxDynLod : Steady ? "18,19.5,0.5,0.85" : Find(ProfileId).DynLod;
            if (KeepWorld && In90 && Knows(Exe090, "LARP_KEEP_WORLD_BUDGETS")) env["LARP_KEEP_WORLD_BUDGETS"] = "1";
            if (Loader3) env["LARP_DSTORAGE_TOPOLOGY_V2"] = "1";
            // Sans ray tracing, la poussiere des voitures ressort en points blancs : le moteur la laisse de cote.
            if (SoftRt && In90 && Knows(Exe090, "LARP_CLEAN_CARS")) env["LARP_CLEAN_CARS"] = "1";
            // Cryonix-mesure.exe : le moteur note dans le journal ce que chaque etape coute a la carte.
            if (Path.GetFileName(Application.ExecutablePath).IndexOf("mesure", StringComparison.OrdinalIgnoreCase) >= 0) env["LARP_CARD_TIMES"] = "1";
            // Cryonix-mesure-envois.exe : la meme mesure, les envois a la carte passant dans la file du dessin.
            if (Path.GetFileName(Application.ExecutablePath).IndexOf("mesure-envois", StringComparison.OrdinalIgnoreCase) >= 0) env["LARP_PRELUDE_UPLOADS"] = "all";
            return info;
        }

        /// Une GTX 1660 (6 Go) deborde de sa memoire avec la valeur du moteur, 1732 Mo. Les autres
        /// cartes gardent la leur : sur une GTX 1650 (4 Go), elle est deja plus basse que celle-ci.
        string Budget
        {
            get
            {
                int mb = Find(ProfileId).StreamMb;
                bool six = Regex.IsMatch(Card, @"\bGTX\s*1660\b", RegexOptions.IgnoreCase);
                return mb > 0 && six && SoftRt ? " --stream-budget " + mb.ToString(CultureInfo.InvariantCulture) : "";
            }
        }

        /// Un argument Windows entre guillemets ; un chemin peut finir par une barre ("G:\").
        public static string Quote(string arg)
        {
            int slashes = 0;
            while (slashes < arg.Length && arg[arg.Length - 1 - slashes] == '\\') slashes++;
            return "\"" + arg + new string('\\', slashes) + "\"";
        }
    }

    // ------------------------------------------------------------- sessions

    sealed class Session
    {
        public DateTime Start;
        public int Seconds, Cuts, RamMin;
        public double Fps, Low;
        public string Profile = "", Version = "", Motor = "";
        public double CutsPerHour { get { return Seconds == 0 ? 0 : Cuts * 3600.0 / Seconds; } }

        public string Save()
        {
            return string.Join(";", new[] { Start.ToString("s", CultureInfo.InvariantCulture), Seconds.ToString(CultureInfo.InvariantCulture),
                Fps.ToString("0.0", CultureInfo.InvariantCulture), Low.ToString("0.0", CultureInfo.InvariantCulture),
                Cuts.ToString(CultureInfo.InvariantCulture), RamMin.ToString(CultureInfo.InvariantCulture), Profile, Version, Motor });
        }

        public static Session Load(string line)
        {
            string[] p = line.Split(new[] { ';' });
            var s = new Session();
            if (p.Length < 8 || !DateTime.TryParseExact(p[0], "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out s.Start)) return null;
            if (!int.TryParse(p[1], out s.Seconds) || !int.TryParse(p[4], out s.Cuts) || !int.TryParse(p[5], out s.RamMin)) return null;
            if (!double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out s.Fps)) return null;
            if (!double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out s.Low)) return null;
            s.Profile = p[6];
            s.Version = p[7];
            // Avant Cryonix 1.4, il n'y avait que la base 0.7.5.
            s.Motor = p.Length > 8 ? p[8] : s.Version.StartsWith("1.0") || s.Version.StartsWith("1.1") || s.Version.StartsWith("1.2") || s.Version.StartsWith("1.3") ? "0.7.5" : "";
            return s;
        }

        /// Ce qui a change depuis la session d'avant. Vide si l'une des deux est trop courte pour comparer.
        public string Against(Session old)
        {
            if (old == null || Seconds < 600 || old.Seconds < 600 || old.Cuts == 0) return "";
            int cut = (int)Math.Round(100 * (CutsPerHour - old.CutsPerHour) / old.CutsPerHour), fps = (int)Math.Round(Fps - old.Fps);
            string a = Math.Abs(cut) < 10 ? T.S("Autant de coupures", "As many stutters")
                : cut > 100 ? (CutsPerHour / old.CutsPerHour).ToString("0.0", CultureInfo.CurrentCulture) + T.S(" fois plus de coupures", " times the stutters")
                : Math.Abs(cut) + T.S(" % de coupures en ", "% ") + (cut < 0 ? T.S("moins", "fewer stutters") : T.S("plus", "more stutters"));
            string b = fps == 0 ? T.S("mêmes FPS", "same FPS") : Math.Abs(fps) + " FPS " + (fps > 0 ? T.S("de plus", "more") : T.S("de moins", "fewer"));
            return a + ", " + b + T.S(" qu'avant", " than before") + (old.Motor.Length > 0 && old.Motor != Motor ? " (" + T.S("moteur ", "engine ") + old.Motor + ")" : "");
        }
    }

    /// Lit le journal du moteur ligne par ligne : FPS reels, coupures, memoire.
    sealed class Meter
    {
        static readonly Regex Window = new Regex(@"host: ([\d.]+) fps, .*?(\d+) draws/frame");
        static readonly Regex Hitch = new Regex(@"hitch: .*?dt_ms=([\d.]+)");
        readonly object gate = new object();
        readonly List<float> fps = new List<float>();
        readonly List<KeyValuePair<int, int>> cutAt = new List<KeyValuePair<int, int>>();
        DateTime start;
        int cuts, ram, ramMin = int.MaxValue, card, budget;
        float now;
        bool world;
        string profile = "", version = "", motor = "";
        static readonly Regex Making = new Regex(@"\((\d+) being made\)");
        readonly List<KeyValuePair<int, int>> left = new List<KeyValuePair<int, int>>();

        /// Shaders encore a preparer, et les minutes restantes au rythme des trois dernieres (-1 : trop tot pour le dire).
        public int ToMake(out int minutes)
        {
            lock (gate)
            {
                minutes = -1;
                if (left.Count == 0) return 0;
                KeyValuePair<int, int> first = left[0], last = left[left.Count - 1];
                int passed = last.Key - first.Key, done = first.Value - last.Value;
                if (passed >= 60 && done > 0) minutes = (int)Math.Ceiling(last.Value / (double)done * passed / 60);
                return last.Value;
            }
        }

        void Left(string line, int count)
        {
            DateTime t;
            if (!DateTime.TryParse(line.Substring(0, 19) + "Z", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return;
            int at = (int)(t - start).TotalSeconds;
            // Le compte monte d'abord, pendant que le jeu annonce ses shaders : l'estimation repart alors de zero.
            if (left.Count > 0 && count > left[left.Count - 1].Value) left.Clear();
            left.Add(new KeyValuePair<int, int>(at, count));
            while (left.Count > 2 && at - left[0].Key > 180) left.RemoveAt(0);
        }

        public void Feed(string line)
        {
            lock (gate)
            {
                if (line.StartsWith("Cryonix ", StringComparison.Ordinal))
                {
                    string[] head = line.Split(new[] { '|' });
                    version = head[0].Substring(8).Trim();
                    if (head.Length > 2) profile = head[2].Trim();
                    Match named = Regex.Match(line, @"\bmoteur=(\S+)");
                    motor = named.Success ? named.Groups[1].Value : "0.7.5";
                    return;
                }
                if (start == default(DateTime) && line.Length > 20 && line[4] == '-' && line[10] == 'T')
                    DateTime.TryParse(line.Substring(0, 19) + "Z", CultureInfo.InvariantCulture, DateTimeStyles.None, out start);
                Match m;
                if (line.Contains(" draws/frame") && (m = Window.Match(line)).Success)
                {
                    now = Number(m.Groups[1].Value);
                    // Sous 1500 objets par image, c'est un menu ou un chargement.
                    world = Number(m.Groups[2].Value) > 1500;
                    if (world) fps.Add(now);
                    Match making = Making.Match(line);
                    if (making.Success && start != default(DateTime)) Left(line, (int)Number(making.Groups[1].Value));
                }
                else if (world && line.Contains("hitch: ") && (m = Hitch.Match(line)).Success)
                {
                    float ms = Number(m.Groups[1].Value);
                    if (ms > 100) { cuts++; cutAt.Add(new KeyValuePair<int, int>(fps.Count * 5, (int)ms)); }
                }
                else if (line.Contains("card memory summary"))
                {
                    ram = Field(line, "pc_ram_free_mb=");
                    card = Field(line, " card_mb=");
                    budget = Field(line, " budget_mb=");
                    if (world && ram > 0) ramMin = Math.Min(ramMin, ram);
                }
            }
        }

        static float Number(string text)
        {
            float v;
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        static int Field(string line, string name)
        {
            int at = line.IndexOf(name, StringComparison.Ordinal), v = 0;
            if (at < 0) return 0;
            for (at += name.Length; at < line.Length && line[at] >= '0' && line[at] <= '9'; at++) v = v * 10 + line[at] - '0';
            return v;
        }

        public void Live(out float fpsNow, out bool inWorld, out int cardMb, out int budgetMb, out int cutCount, out int seconds, out float[] recent)
        {
            lock (gate)
            {
                fpsNow = now; inWorld = world; cardMb = card; budgetMb = budget; cutCount = cuts; seconds = fps.Count * 5;
                int n = Math.Min(60, fps.Count);
                recent = fps.GetRange(fps.Count - n, n).ToArray();
            }
        }

        /// La session, ou rien si on a joue moins de trois minutes.
        public Session Done()
        {
            lock (gate)
            {
                if (fps.Count < 36) return null;
                var sorted = new List<float>(fps);
                sorted.Sort();
                var s = new Session();
                s.Start = start == default(DateTime) ? DateTime.Now : start;
                s.Seconds = fps.Count * 5;
                s.Fps = sorted[sorted.Count / 2];
                s.Low = sorted[sorted.Count / 20];
                s.Cuts = cuts;
                s.RamMin = ramMin == int.MaxValue ? 0 : ramMin;
                s.Profile = profile;
                s.Version = version;
                s.Motor = motor;
                return s;
            }
        }

        public Curve Curve()
        {
            lock (gate)
            {
                var c = new Curve();
                c.Fps = fps.ToArray();
                c.Cuts.AddRange(cutAt);
                return c;
            }
        }

        public static Session Read(string file) { return Scan(file).Done(); }

        public static Meter Scan(string file)
        {
            var m = new Meter();
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var r = new StreamReader(f, Encoding.UTF8))
            {
                string line;
                while ((line = r.ReadLine()) != null) m.Feed(line);
            }
            return m;
        }
    }

    sealed class History
    {
        const int KeepLogs = 8;
        readonly string root;
        public readonly List<Session> All = new List<Session>();
        public History(string root) { this.root = root; }
        string Table { get { return Path.Combine(root, "cryonix-sessions.csv"); } }
        string Logs { get { return Path.Combine(root, "logs"); } }

        public void Load()
        {
            if (File.Exists(Table))
            {
                foreach (string line in File.ReadAllLines(Table)) { Session s = Session.Load(line); if (s != null) All.Add(s); }
                // La 1.4.0 ne notait pas encore le moteur : son journal le dit.
                Session last = All.Count == 0 ? null : All[All.Count - 1];
                string fresh = Path.Combine(Logs, "cryonix.log");
                if (last != null && last.Motor.Length == 0 && File.Exists(fresh))
                    using (var f = new FileStream(fresh, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var r = new StreamReader(f, Encoding.UTF8))
                    {
                        Match m = Regex.Match(r.ReadLine() ?? "", @"\bmoteur=(\S+)");
                        if (m.Success) last.Motor = m.Groups[1].Value;
                    }
                return;
            }
            // Premiere fois : reprend les deux derniers journaux.
            foreach (string name in new[] { "cryonix.log.old", "cryonix.log" })
            {
                string file = Path.Combine(Logs, name);
                if (!File.Exists(file)) continue;
                Session s = Meter.Read(file);
                if (s != null) All.Add(s);
            }
            Write();
        }

        public void Add(Session s) { All.Add(s); Write(); }

        string CurveFile(Session s) { return Path.Combine(root, "sessions", s.Start.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + ".txt"); }
        public Curve Curve(Session s) { return File.Exists(CurveFile(s)) ? Cryonix.Curve.Load(File.ReadAllText(CurveFile(s))) : null; }
        public void Keep(Session s, Curve c)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CurveFile(s)));
            File.WriteAllText(CurveFile(s), c.Save());
        }

        /// Les journaux encore la donnent leur graphique aux sessions d'avant la 2.4. Long sur un disque dur : hors de la fenetre.
        public int Recover()
        {
            int made = 0;
            var known = new List<Session>(All);
            var logs = new List<string>();
            string dir = Path.Combine(Logs, "sessions"), fresh = Path.Combine(Logs, "cryonix.log");
            if (Directory.Exists(dir)) logs.AddRange(Directory.GetFiles(dir, "*.log"));
            if (File.Exists(fresh)) logs.Add(fresh);
            foreach (string file in logs)
            {
                // L'heure de la premiere ligne dit de quelle session il s'agit, sans lire le reste.
                DateTime start = default(DateTime);
                using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f, Encoding.UTF8))
                {
                    string line;
                    for (int i = 0; i < 80 && start == default(DateTime) && (line = r.ReadLine()) != null; i++)
                        if (line.Length > 20 && line[4] == '-' && line[10] == 'T') DateTime.TryParse(line.Substring(0, 19) + "Z", CultureInfo.InvariantCulture, DateTimeStyles.None, out start);
                }
                Session s = known.Find(delegate(Session k) { return k.Start == start; });
                if (s == null || File.Exists(CurveFile(s))) continue;
                Meter m = Meter.Scan(file);
                if (m.Done() == null) continue;
                Keep(s, m.Curve());
                made++;
            }
            return made;
        }

        /// Temps joue avec Cryonix avant cette date, en secondes. Menus et chargements ne comptent pas.
        public int Played(DateTime until)
        {
            int sum = 0;
            foreach (Session s in All)
                if (s.Start < until) sum += (int)Math.Min(s.Seconds, (until - s.Start).TotalSeconds);
            return sum;
        }
        public int Played() { return Played(DateTime.MaxValue); }

        public int On(DateTime day)
        {
            int sum = 0;
            foreach (Session s in All) if (s.Start.Date == day.Date) sum += s.Seconds;
            return sum;
        }

        void Write()
        {
            var lines = new List<string>();
            foreach (Session s in All.GetRange(Math.Max(0, All.Count - 5000), Math.Min(5000, All.Count))) lines.Add(s.Save());
            File.WriteAllLines(Table, lines.ToArray());
        }

        /// Range le journal precedent avec sa date, et ne garde que les derniers.
        public void KeepLog(string log)
        {
            if (!File.Exists(log)) return;
            string dir = Path.Combine(Logs, "sessions");
            Directory.CreateDirectory(dir);
            string to = Path.Combine(dir, File.GetLastWriteTime(log).ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + ".log");
            if (File.Exists(to)) File.Delete(to);
            File.Move(log, to);
            var old = new List<string>(Directory.GetFiles(dir, "*.log"));
            old.Sort(StringComparer.Ordinal);
            for (int i = 0; i < old.Count - KeepLogs; i++) File.Delete(old[i]);
        }
    }

    // ------------------------------------------------------------- histoire

    struct Mission { public DateTime At; public string Name; }

    /// Le jeu ecrit le nom de la mission en clair au debut de chaque sauvegarde ; le reste est chiffre.
    /// Cryonix lit ce nom, sans jamais ecrire dans les sauvegardes, et note quand il change.
    sealed class Story
    {
        readonly string file;
        public readonly List<Mission> All = new List<Mission>();
        public DateTime Saved;
        public Story(string root) { file = Path.Combine(root, "cryonix-missions.csv"); }

        public static string TitleOf(string save)
        {
            var b = new byte[296];
            using (var f = new FileStream(save, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                for (int at = 0, n; at < b.Length; at += n) if ((n = f.Read(b, at, b.Length - at)) == 0) return "";
            if (b[0] != 'A' || b[1] != 'S' || b[2] != 'A' || b[3] != 'V') return "";
            string t = Encoding.Unicode.GetString(b, 40, 256);
            int end = t.IndexOf('\0');
            if (end >= 0) t = t.Substring(0, end);
            t = Regex.Replace(t, @"^\(Auto\)\s*", "").Trim();
            foreach (char c in t) if (char.IsControl(c) || c == '\uFFFD') return "";
            return t;
        }

        /// Toutes les sauvegardes de partie d'un dossier, de la plus ancienne a la plus recente.
        static List<Mission> Scan(string folder)
        {
            var found = new List<Mission>();
            if (!Directory.Exists(folder)) return found;
            foreach (string slot in Directory.GetDirectories(folder, "SARC*", SearchOption.AllDirectories))
                foreach (string version in Directory.GetDirectories(slot, "v*"))
                    try
                    {
                        string save = Path.Combine(version, "0");
                        if (!File.Exists(save)) continue;
                        var m = new Mission();
                        m.At = File.GetLastWriteTime(save);
                        m.Name = TitleOf(save);
                        if (m.Name.Length > 0) found.Add(m);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
            found.Sort(delegate(Mission a, Mission b) { return a.At.CompareTo(b.At); });
            return found;
        }

        public void Load(string saves)
        {
            if (File.Exists(file))
                foreach (string line in File.ReadAllLines(file))
                {
                    int cut = line.IndexOf(';');
                    var m = new Mission();
                    if (cut < 1 || !DateTime.TryParseExact(line.Substring(0, cut), "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out m.At)) continue;
                    m.Name = line.Substring(cut + 1);
                    All.Add(m);
                }
            else
            {
                // Premiere fois : les copies de sauvegardes deja presentes donnent le debut du journal.
                var past = new List<Mission>();
                string title = Path.GetDirectoryName(saves);
                if (title != null && Directory.Exists(title))
                    foreach (string copy in Directory.GetDirectories(title, "saves-backup*")) past.AddRange(Scan(copy));
                if (title != null) past.AddRange(Scan(Path.Combine(Path.GetDirectoryName(title) + "-avant-081", Path.GetFileName(title), "saves")));
                past.Sort(delegate(Mission a, Mission b) { return a.At.CompareTo(b.At); });
                foreach (Mission m in past) Note(m);
            }
            Look(saves);
        }

        bool Note(Mission m)
        {
            foreach (Mission old in All) if (old.Name == m.Name) return false;
            All.Add(m);
            return true;
        }

        /// Vrai quand une mission nouvelle est apparue.
        public bool Look(string saves)
        {
            List<Mission> now = Scan(saves);
            if (now.Count == 0) return false;
            Saved = now[now.Count - 1].At;
            Current = now[now.Count - 1].Name;
            bool news = false;
            foreach (Mission m in now) news |= Note(m);
            if (news || !File.Exists(file))
            {
                var lines = new List<string>();
                foreach (Mission m in All) lines.Add(m.At.ToString("s", CultureInfo.InvariantCulture) + ";" + m.Name);
                File.WriteAllLines(file, lines.ToArray());
            }
            return news;
        }
        public string Current = "";
    }

    // ------------------------------------------------------- test de la fumee

    /// Coupe un effet a la fois pendant que le jeu tourne, et garde une image de chacun. Le moteur de test
    /// relit son fichier deux fois par seconde ; tout redevient normal entre deux essais et a la fin.
    sealed class Haze
    {
        public struct Try { public string Name, Lines; }
        static Try T(string name, string lines) { var t = new Try(); t.Name = name; t.Lines = lines; return t; }
        // 20 decembre. Premier test : particules, air, reflets, diffusion, cache, vitres, portails et lampes ecartes.
        // Deuxieme : meme vue nette puis enfumee a 3 s d'ecart, et le jeu passe alors de 990 a 1940 objets par image.
        // Troisieme : les memes programmes tournent avec et sans fumee, ce sont donc leurs donnees qui changent.
        // Couper un programme laisse son dernier resultat en memoire : "zero" le laisse tourner et efface ce qu'il ecrit.
        const string LocalLights = "dafaedf3b3cf3c09 0d6e8ac93ccea91b 4a88a9732b2f30c4 20ab5ea44cad8dca 782e8e19cfa21ce1 4c97c2ac777ebc3c 962a7cfc5520cf4f 2dc1a06791036e46 " +
            "6697dff15287e544 8d0899ce5fcf72a7 ab8bd5a9904baf76 2d1a812e23c2b70f 7a071f906f98311b 06796b9a23b4a7b1 a9983f75e1e974a1 4c9cd93d98b9347f " +
            "e71c92f2a86c8760 fb251bdc3c450bd3 b90ad53ea8b086b0 c5c4a7e31b5aa399 b461734931c923ed 5b919f378a79b1a1 1ac5f63486c4698b 542917a7b1af4dcd " +
            "5e197ce95da2d6ad e510f34f4e2abadb 9c15f00bc28065f6 d1934235b4c1a802 13f18b271bfdaca6 95233550c259a69e 4fed4bf6248dbea2 7398df71d31fc190";
        public static readonly Try[] All =
        {
            T("LampesDansAir", "zero = " + LocalLights),
            T("ReconstructRaymarch", "zero = d9978c76c746d809 982f3cccd5c04294"),
            T("AccumulateLocalLight", "zero = b7de1a805fbbac3c"),
            T("ProcessScattering", "zero = e10bafd88a7467ad"),
            T("AerialPerspective", "zero = a4b6503d37087340"),
            T("FogVolumeMixer", "zero = 9381f54ec01b7adb"),
            T("SkyRadianceCache", "zero = 7ec32976ba4a1227"),
            T("LightMap", "zero = f7f9f22551967b84 5fae02b711504eee"),
            T("Diffusion", "zero = f1bebc473f4923fc ce2378e5e8711aad"),
            T("SpatialFilterAlpha", "zero = 0b922bb75dab88ed"),
            T("AtlasParticules", "zero = 2561af9577c47289 cabb87599722e59a"),
            T("FinalGather", "zero = 2dc364df5d3278b8 940c2635dc1312f4"),
        };
        public const int Rounds = 3;
        public static int Views = 0;
        public static int Steps { get { return Views + Rounds * All.Length; } }

        readonly string file, folder, ran;
        readonly Action<string> shoot;
        readonly Action<int> said;
        readonly int hold, rest;
        volatile bool stop;
        public const string Nothing = "; Test de la fumee : vide, l'image est celle de d'habitude.\r\n";

        /// `shoot` garde une image sous ce nom ; `said` donne l'avancement, puis -1 a la fin.
        /// `ran` est la liste que le moteur ecrit quand on cesse d'enregistrer.
        public Haze(string file, string ran, string folder, Action<string> shoot, Action<int> said, int hold, int rest)
        {
            this.file = file; this.ran = ran; this.folder = folder; this.shoot = shoot; this.said = said; this.hold = hold; this.rest = rest;
        }
        public void Stop() { stop = true; }

        void Ask(string lines, int wait)
        {
            File.WriteAllText(file, Nothing + lines + "\r\n");
            for (int t = 0; t < wait && !stop; t += 50) Thread.Sleep(50);
        }

        public void Run()
        {
            try
            {
                Directory.CreateDirectory(folder);
                for (int i = 1; i <= Views && !stop; i++)
                {
                    said(i);
                    string view = Path.Combine(folder, "vue-" + i.ToString("00"));
                    DateTime old = File.GetLastWriteTimeUtc(ran);
                    Ask("record = 1", rest);
                    shoot(view + ".jpg");
                    Ask("", 0);
                    for (int t = 0; t < rest && !stop && File.GetLastWriteTimeUtc(ran) == old; t += 50) Thread.Sleep(50);
                    if (!stop && File.GetLastWriteTimeUtc(ran) != old) { Thread.Sleep(30); File.Copy(ran, view + ".txt", true); }
                }
                // Le temps de se placer dans la fumee.
                if (!stop) { said(Views + 1); Ask("", Views > 0 ? 4 * rest : rest); }
                for (int k = 0; k < Rounds * All.Length && !stop; k++)
                {
                    said(Views + 1 + k);
                    Try one = All[k % All.Length];
                    // L'image normale juste avant : si elle a change, c'est le jeu qui a bouge, pas l'effet coupe.
                    string name = Path.Combine(folder, "coupe-" + (k + 1).ToString("00") + "-" + one.Name);
                    shoot(name + "-avant.jpg");
                    Ask(one.Lines, hold);
                    if (!stop) shoot(name + ".jpg");
                    Ask("", rest);
                }
                if (!stop) shoot(Path.Combine(folder, "fin-normal.jpg"));
            }
            finally
            {
                try { File.WriteAllText(file, Nothing); } catch (Exception) { }
                said(-1);
            }
        }

        /// Une image toute noire : Windows n'a pas laisse lire l'ecran du jeu.
        public static bool Black(Bitmap b)
        {
            for (int y = 1; y < 24; y++)
                for (int x = 1; x < 40; x++)
                {
                    Color c = b.GetPixel(b.Width * x / 40, b.Height * y / 24);
                    if (c.R + c.G + c.B > 24) return false;
                }
            return true;
        }
    }

    // ------------------------------------------------------------- discord

    /// Dit a l'appli Discord de ce PC qu'on joue, par son canal local. Rien ne passe par Internet depuis Cryonix,
    /// et aucune panne de Discord ne peut gener le jeu.
    sealed class Presence
    {
        readonly Func<Stream> open;
        readonly string id;
        readonly int pid, retry, pace;
        readonly long since;
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        string details = "", state = "", big = "", hover = "";
        /// Les images que le joueur a deposees sur la page de son application, par nom. Une image absente
        /// s'afficherait en point d'interrogation : seules celles qui existent sont demandees.
        volatile HashSet<string> art = new HashSet<string>();
        /// Discord a refuse le statut complet : le statut simple d'avant.
        volatile bool plain;
        public const string Game = "Grand Theft Auto VI", Warm = "jeu", Cold = "attente", Mark = "cryonix";
        bool stop;
        int nonce;
        /// "" : pas encore relie, "ok" : affiche, sinon ce que Discord a repondu.
        public volatile string Status = "";

        public Presence(string id, int pid, DateTime start) : this(id, pid, start, Pipe, 15000)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { art = Names(Ask("https://discord.com/api/v9/oauth2/applications/" + id + "/assets")); wake.Set(); }
                catch (Exception) { }
            });
        }

        /// La liste publique des images d'une application ; ni compte ni mot de passe.
        static string Ask(string url)
        {
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            var r = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
            r.UserAgent = "Cryonix/" + Engine.Version;
            r.Timeout = r.ReadWriteTimeout = 10000;
            using (System.Net.WebResponse a = r.GetResponse())
            using (var t = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return t.ReadToEnd();
        }

        public static HashSet<string> Names(string json)
        {
            var found = new HashSet<string>();
            foreach (Match m in Regex.Matches(json, "\"name\":\\s*\"([^\"]+)\"")) found.Add(m.Groups[1].Value);
            return found;
        }
        public HashSet<string> Art { set { art = value; } }

        public Presence(string id, int pid, DateTime start, Func<Stream> open, int retry)
        {
            this.id = id; this.pid = pid; this.open = open; this.retry = retry; pace = Math.Min(15000, retry);
            since = (long)(start.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            var t = new Thread(Loop);
            t.IsBackground = true;
            t.Start();
        }

        /// Un numero d'application Discord : 17 a 20 chiffres, seuls.
        public static string IdIn(string text)
        {
            Match m = Regex.Match(text ?? "", @"^\s*(\d{17,20})\s*$");
            return m.Success ? m.Groups[1].Value : "";
        }

        /// playing : la grande image du jeu, sinon celle de l'attente. hover : le texte au survol de l'image.
        public void Show(string details, string state, bool playing, string hover)
        {
            lock (gate)
            {
                string big = playing ? Warm : Cold;
                if (this.details == details && this.state == state && this.big == big && this.hover == hover) return;
                this.details = details; this.state = state; this.big = big; this.hover = hover;
            }
            wake.Set();
        }

        public void Close() { lock (gate) stop = true; wake.Set(); }
        bool Stopped { get { lock (gate) return stop; } }

        static Stream Pipe()
        {
            for (int i = 0; i < 10; i++)
            {
                var p = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.Asynchronous);
                try { p.Connect(200); return p; }
                catch (Exception) { p.Dispose(); }
            }
            return null;
        }

        static string Text(string v)
        {
            var b = new StringBuilder("\"");
            foreach (char c in v)
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < ' ') b.Append(' ');
                else b.Append(c);
            return b.Append('"').ToString();
        }

        static void Send(Stream s, int op, string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json), all = new byte[8 + body.Length];
            BitConverter.GetBytes(op).CopyTo(all, 0);
            BitConverter.GetBytes(body.Length).CopyTo(all, 4);
            body.CopyTo(all, 8);
            lock (s) { if (!s.WriteAsync(all, 0, all.Length).Wait(5000)) throw new IOException("Discord ne repond pas"); }
        }

        static bool Fill(Stream s, byte[] b)
        {
            for (int at = 0, n; at < b.Length; at += n) if ((n = s.ReadAsync(b, at, b.Length - at).Result) == 0) return false;
            return true;
        }

        void Loop()
        {
            while (!Stopped)
            {
                try { using (Stream s = open()) if (s != null) Talk(s); }
                catch (Exception) { }
                if (Status == "ok") Status = "";
                // Un numero refuse le restera : inutile d'insister.
                if (Status.Length > 0) return;
                for (int waited = 0; waited < retry && !Stopped; waited += 250) Thread.Sleep(Math.Min(250, retry));
            }
        }

        void Talk(Stream s)
        {
            var ready = new ManualResetEvent(false);
            bool gone = false;
            Send(s, 0, "{\"v\":1,\"client_id\":\"" + id + "\"}");
            var ear = new Thread(delegate()
            {
                try
                {
                    var head = new byte[8];
                    while (Fill(s, head))
                    {
                        int op = BitConverter.ToInt32(head, 0), size = BitConverter.ToInt32(head, 4);
                        if (size < 0 || size > 1 << 20) break;
                        var body = new byte[size];
                        if (!Fill(s, body)) break;
                        string json = Encoding.UTF8.GetString(body);
                        if (op == 3) Send(s, 4, json);
                        else if (op == 2 || json.Contains("\"evt\":\"ERROR\""))
                        {
                            Match m = Regex.Match(json, "\"message\":\\s*\"([^\"]{1,80})");
                            // Un refus a la poignee de main est definitif ; une coupure plus tard ne l'est pas.
                            // Le statut complet refuse : le simple est essaye avant de conclure.
                            if (op == 1 && ready.WaitOne(0) && !plain) { plain = true; wake.Set(); continue; }
                            if (!ready.WaitOne(0) || op == 1) Status = m.Success ? m.Groups[1].Value : "refus";
                            if (op == 2) break;
                        }
                        else if (json.Contains("\"evt\":\"READY\"")) ready.Set();
                        else if (json.Contains("SET_ACTIVITY")) Status = "ok";
                    }
                }
                catch (Exception) { }
                gone = true;
                ready.Set();
                wake.Set();
            });
            ear.IsBackground = true;
            ear.Start();
            if (!ready.WaitOne(10000)) return;
            string sent = null;
            int at = 0;
            while (!gone)
            {
                bool end; string now;
                lock (gate) { end = stop; now = details.Length > 0 ? Shown() : null; }
                if (end) { Send(s, 1, Activity("null")); Thread.Sleep(200); return; }
                // Discord ne montre qu'un changement toutes les quinze secondes.
                int early = sent == null ? 0 : pace - unchecked(Environment.TickCount - at);
                if (now != null && now != sent && early <= 0) { Send(s, 1, Activity(now)); sent = now; at = Environment.TickCount; }
                wake.WaitOne(now != null && now != sent ? Math.Max(50, Math.Min(5000, early)) : 5000);
            }
        }

        /// Discord refuse un texte de moins de 2 ou de plus de 128 caracteres.
        static string Fit(string v) { return Text(v.Length > 120 ? v.Substring(0, 119) + "\u2026" : v); }

        string Shown()
        {
            var b = new StringBuilder("{");
            if (!plain) b.Append("\"type\":0,\"name\":").Append(Text(Game)).Append(',');
            b.Append("\"details\":").Append(Fit(details));
            if (state.Length > 1) b.Append(",\"state\":").Append(Fit(state));
            HashSet<string> have = art;
            if (!plain && have.Contains(big))
            {
                b.Append(",\"assets\":{\"large_image\":").Append(Text(big));
                if (hover.Length > 1) b.Append(",\"large_text\":").Append(Fit(hover));
                if (have.Contains(Mark)) b.Append(",\"small_image\":").Append(Text(Mark)).Append(",\"small_text\":").Append(Text(T.S("Lancé avec Cryonix", "Started with Cryonix")));
                b.Append('}');
            }
            return b.Append(",\"timestamps\":{\"start\":").Append(since).Append("},\"instance\":false}").ToString();
        }

        string Activity(string shown)
        {
            return "{\"cmd\":\"SET_ACTIVITY\",\"args\":{\"pid\":" + pid + ",\"activity\":" + shown + "},\"nonce\":\"" + ++nonce + "\"}";
        }
    }

    // ---------------------------------------------------- mise a jour moteur

    /// Compile le moteur depuis le dossier "source" voisin, a la place de l'ancien script.
    sealed class Builder
    {
        readonly string app, home;
        public Builder(string app)
        {
            this.app = app;
            DirectoryInfo up = Directory.GetParent(app.TrimEnd('\\', '/'));
            home = up == null ? app : up.FullName;
        }
        /// La 0.8.1 a ses sources et son dossier de compilation : l'autre moteur n'est jamais recompile avec.
        /// Le moteur du test de la fumee passe d'abord quand ses sources viennent de changer.
        bool Next { get { return File.Exists(Path.Combine(home, "source-081", "Cargo.toml")) && !(File.Exists(Trial081) && File.Exists(Lab) && Newer(Path.Combine(home, "source"), File.GetLastWriteTimeUtc(Lab))); } }
        /// La 0.9.0 d'abord, tant qu'elle n'est pas compilee ou que ses sources ont change.
        public bool For90 { get { return File.Exists(Path.Combine(home, "source-090", "Cargo.toml")) && (!File.Exists(Trial090) || Newer(Path.Combine(home, "source-090"), File.GetLastWriteTimeUtc(Trial090))); } }
        string Source { get { return Path.Combine(home, For90 ? "source-090" : Next ? "source-081" : "source"); } }
        string Target { get { return Path.Combine(home, For90 ? "build-090" : Next ? "build-081" : "build"); } }
        string Built { get { return Path.Combine(Target, "x86_64-pc-windows-msvc", "release", "vodka.exe"); } }
        string Engine { get { return Path.Combine(app, "vodka.exe"); } }
        string Stable { get { return Path.Combine(app, "vodka-stable.exe"); } }
        string Lab { get { return Path.Combine(app, "vodka-fumee.exe"); } }
        string Trial081 { get { return Path.Combine(app, "vodka-081.exe"); } }
        string Trial090 { get { return Path.Combine(app, "vodka-090.exe"); } }
        public string Log { get { return Path.Combine(app, "logs", "moteur.log"); } }

        /// Vrai quand le code source est plus recent que le moteur installe.
        public bool Pending()
        {
            if (!File.Exists(Path.Combine(Source, "Cargo.toml")) || !File.Exists(Engine)) return false;
            if (For90 || (Next && !File.Exists(Trial081))) return true;
            DateTime engine = File.GetLastWriteTimeUtc(Next ? Trial081 : Engine);
            if (!Next && File.Exists(Lab) && File.GetLastWriteTimeUtc(Lab) > engine) engine = File.GetLastWriteTimeUtc(Lab);
            return Newer(Source, engine);
        }

        static bool Newer(string source, DateTime engine)
        {
            foreach (string part in new[] { "crates", "apps" })
            {
                string dir = Path.Combine(source, part);
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "*.rs", SearchOption.AllDirectories))
                    if (File.GetLastWriteTimeUtc(f) > engine) return true;
            }
            return false;
        }

        public ProcessStartInfo Command()
        {
            string bin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo", "bin");
            string cargo = Path.Combine(bin, "cargo.exe");
            var info = new ProcessStartInfo(File.Exists(cargo) ? cargo : "cargo.exe");
            info.Arguments = "+1.98.1 build --release --locked -p larp --target x86_64-pc-windows-msvc";
            info.WorkingDirectory = Source;
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = info.RedirectStandardError = true;
            info.StandardOutputEncoding = info.StandardErrorEncoding = Encoding.UTF8;
            var env = info.EnvironmentVariables;
            env["PATH"] = env["PATH"] + ";" + bin;
            env["RUSTUP_HOME"] = Path.Combine(home, "rust", "rustup");
            env["CARGO_HOME"] = Path.Combine(home, "rust", "cargo");
            env["CARGO_TARGET_DIR"] = Target;
            env["RUSTFLAGS"] = "-C target-cpu=x86-64-v3";
            env["VODKA_SKIP_SHADERS"] = "1";
            return info;
        }

        /// Met le moteur en place a l'abri la premiere fois, puis pose le nouveau a cote, a l'essai.
        /// Rend "0.9.0", "0.8.1" ou "" (le moteur du test de la fumee).
        public string Install()
        {
            string which = For90 ? "0.9.0" : Next ? "0.8.1" : "";
            string slot = which == "0.9.0" ? Trial090 : which == "0.8.1" ? Trial081 : Lab;
            if (!File.Exists(Stable)) File.Copy(Engine, Stable);
            File.Copy(Built, slot, true);
            File.SetLastWriteTimeUtc(slot, DateTime.UtcNow);
            return which;
        }
    }

    // --------------------------------------------------------------- dessin

    sealed class Spot
    {
        public string Id;
        public RectangleF At;
        public Action Click;
    }

    sealed partial class MainForm : Form
    {
        readonly Engine engine;
        readonly History history;
        readonly Story story;
        readonly Builder builder;
        readonly float scale;
        readonly List<Spot> spots = new List<Spot>();
        readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer frame = new System.Windows.Forms.Timer();
        string page = "play", hot = "", focus = "play", status = "", notice, buildLine = "";
        bool warn, showFocus, preparing, building, closing, stopping, updateReady, settled, vodkaSaves;
        Process child;
        StreamWriter log;
        Meter meter;
        /// La mesure en cours, du telechargement au dernier trajet.
        Bench bench;
        readonly object logLock = new object();
        double ramFree;

        [StructLayout(LayoutKind.Sequential)]
        struct FlashInfo { public uint Size; public IntPtr Window; public uint Flags, Count, Timeout; }
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FlashInfo info);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

        public MainForm()
        {
            engine = new Engine(AppDomain.CurrentDomain.BaseDirectory);
            history = new History(engine.Root);
            story = new Story(engine.Root);
            builder = new Builder(engine.Root);
            updater = new Updater(engine.Root, Application.ExecutablePath);
            using (Graphics g = CreateGraphics()) scale = Math.Max(1f, g.DpiX / 96f);
            Text = "Cryonix";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size((int)(W * scale), (int)(H * scale));
            BackColor = Ink.Back;
            DoubleBuffered = true;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            for (int i = 0; i < flakes.Length; i++) flakes[i] = Flake(true);
            clock.Interval = 1000;
            clock.Tick += delegate { Follow(); if (Awake) { RefreshStatus(); if (Playing) Invalidate(); } };
            clock.Start();
            // La neige s'arrete des que la fenetre n'est plus devant : le jeu garde tout le processeur.
            Sound.On = engine.Sounds;
            frame.Interval = 33;
            frame.Tick += delegate { if (Awake && Breathe()) Invalidate(); };
            frame.Start();
            RefreshStatus();
            ThreadPool.QueueUserWorkItem(delegate { Settle(); });
        }

        /// Ce qui lit le disque, hors de la fenetre : l'historique et l'etat du moteur.
        void Settle()
        {
            try { history.Load(); } catch (Exception x) { Oops(x); }
            try { lock (story) story.Load(engine.Saves); } catch (Exception x) { Oops(x); }
            try { updateReady = builder.Pending(); } catch (Exception) { }
            try { vodkaSaves = Vaults.Read(Path.Combine(Engine.VodkaData, "7952987A", "saves"), From.Vodka) != null; } catch (Exception) { }
            settled = true;
            if (engine.AutoUpdate) ThreadPool.QueueUserWorkItem(delegate { if (updater.Check()) Later(Invalidate); });
            Later(delegate { RefreshStatus(); Invalidate(); });
            try { if (history.Recover() > 0) Later(Invalidate); } catch (Exception x) { Oops(x); }
        }

        /// Une erreur des statistiques ne doit jamais empecher de jouer : elle va dans un fichier.
        bool said;
        void Oops(Exception x)
        {
            if (said) return;
            said = true;
            try { File.WriteAllText(Path.Combine(engine.Root, "logs", "cryonix-erreur.log"), Engine.Version + "\r\n" + x); } catch (Exception) { }
        }

        void Later(Action what) { try { if (IsHandleCreated) BeginInvoke(what); } catch (InvalidOperationException) { } }

        bool Awake { get { return Visible && WindowState != FormWindowState.Minimized; } }
        bool Busy { get { return child != null || bench != null; } }

        // ------------------------------------------------- mises a jour de Cryonix

        Updater updater;
        bool updating;

        void InstallUpdate()
        {
            notice = null;
            if (EngineRuns()) { notice = T.S("Ferme le jeu avant la mise à jour.", "Close the game before updating."); RefreshStatus(); return; }
            if (Busy || updating || updater.Found == null) return;
            updating = true;
            Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                string why = updater.Install();
                Later(delegate
                {
                    updating = false;
                    if (why == null) Restart();
                    else { notice = T.S("La mise à jour ne s'est pas installée : ", "The update did not install: ") + why; RefreshStatus(); Invalidate(); }
                });
            });
        }

        void UndoUpdate()
        {
            notice = null;
            if (EngineRuns()) { notice = T.S("Ferme le jeu d'abord.", "Close the game first."); RefreshStatus(); return; }
            if (Busy || updating) return;
            string why = updater.Undo();
            if (why == null) Restart();
            else { notice = T.S("Retour impossible : ", "Could not go back: ") + why; RefreshStatus(); }
        }

        void Restart()
        {
            try
            {
                var go = new ProcessStartInfo(Application.ExecutablePath, "--apres-maj");
                go.WorkingDirectory = engine.Root;
                go.UseShellExecute = false;
                Process.Start(go);
            }
            catch (Exception) { }
            Close();
        }
        bool Playing { get { return child != null && !preparing && !building && bench == null; } }
        bool Ready { get { return engine.GameFound && File.Exists(engine.Exe); } }

        void Say(string text, bool warning)
        {
            if (status == text && warn == warning) return;
            status = text;
            warn = warning;
            Invalidate();
        }

        void RefreshStatus()
        {
            Pc.Memory(out ramFree);
            if (Busy) return;
            if (notice != null) { Say(notice, true); return; }
            if (!File.Exists(engine.Exe)) Say(T.S("vodka.exe manque à côté de Cryonix.", "vodka.exe is missing next to Cryonix."), true);
            else if (!engine.GameFound) Say(T.S("Choisis le dossier du jeu pour commencer.", "Choose the game folder to start."), true);
            else if (ramFree > 0 && ramFree < 8) Say(Gb(ramFree) + T.S(" de RAM libres. Ferme ce que tu n'utilises pas pour éviter les coupures.", " of RAM free. Close what you do not use to avoid stutter."), true);
            else if (ramFree > 0) Say(Gb(ramFree) + T.S(" de RAM libres, c'est bon.", " of RAM free, good to go."), false);
            else Say("", false);
        }

        // ------------------------------------------------- shaders et reperes

        int toMake, minutes = -1, marks;
        bool waited, listing;
        int ticks;
        void ReadStory()
        {
            try { lock (story) story.Look(engine.Saves); } catch (Exception x) { Oops(x); }
            Later(Invalidate);
        }
        string heavy = "";
        int heavyAt, played, quiet;
        string told = "";
        Presence presence;
        string discordSays = "";

        /// Une fois par seconde, meme reduit : l'avancement des shaders se lit dans la barre des taches.
        void Follow()
        {
            string title = "Cryonix";
            if (Playing && meter != null)
            {
                // Une fois par minute : la derniere sauvegarde porte-t-elle une nouvelle mission ?
                if (++ticks % 60 == 0) ThreadPool.QueueUserWorkItem(delegate { ReadStory(); });
                toMake = meter.ToMake(out minutes);
                float fps; bool world; int card, budget, cuts, seconds; float[] recent;
                meter.Live(out fps, out world, out card, out budget, out cuts, out seconds, out recent);
                if (presence != null)
                {
                    string total = played + seconds < 60 ? "" : Span(played + seconds) + T.S(" de jeu au total", " played in total");
                    if (recent.Length > 0)
                    {
                        string mission = "";
                        if (engine.DiscordMission && Monitor.TryEnter(story)) try { mission = told = story.Current; } finally { Monitor.Exit(story); }
                        else if (engine.DiscordMission) mission = told;
                        quiet = world ? 0 : quiet + 1;
                        // Un chargement de quelques secondes ne change rien ; un menu ou on reste, si.
                        presence.Show(quiet > 20 ? T.S("Dans un menu", "In a menu") : mission.Length > 0 ? T.S("Dernière mission : ", "Last mission: ") + mission : T.S("En pleine partie", "Playing"), total, true, engine.Card.Replace("NVIDIA GeForce ", ""));
                    }
                    else if (toMake > 200)
                        presence.Show(T.S("Prépare les shaders", "Building shaders"), toMake.ToString("N0", CultureInfo.CurrentCulture) + T.S(" restants", " left") + (minutes < 0 ? "" : T.S(", environ ", ", about ") + Span(minutes * 60)), false, total);
                    else presence.Show(T.S("Lance le jeu", "Starting the game"), total, false, "");
                    if (presence.Status.Length > 0 && discordSays != presence.Status) { discordSays = presence.Status; Invalidate(); }
                }
                if (recent.Length == 0 && toMake > 200) { waited = true; title = Remaining() + " | Cryonix"; }
                else if (waited && toMake == 0)
                {
                    waited = false;
                    Sound.Play("pret");
                    var f = new FlashInfo();
                    f.Size = (uint)Marshal.SizeOf(typeof(FlashInfo));
                    f.Window = Handle;
                    f.Flags = 2 | 12;
                    f.Count = 5;
                    try { FlashWindowEx(ref f); } catch (Exception) { }
                }
            }
            if (Text != title) Text = title;
            // Les applis ouvertes, toutes les dix secondes et seulement sur la page Jouer.
            if (Busy || !Awake || page != "play" || listing || (heavyAt != 0 && unchecked(Environment.TickCount - heavyAt) < 10000)) return;
            listing = true;
            heavyAt = Environment.TickCount | 1;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string found = "";
                try { found = Pc.Heavy(!engine.Discord); } catch (Exception) { }
                Later(delegate { listing = false; if (found != heavy) { heavy = found; Invalidate(); } });
                if (!IsHandleCreated) listing = false;
            });
        }

        string Remaining()
        {
            return toMake.ToString("N0", CultureInfo.CurrentCulture) + T.S(" shaders restants", " shaders left") + (minutes < 0 ? "" : T.S(", environ ", ", about ") + Span(minutes * 60));
        }

        const int MarkKey = 0x71; // F2
        void Listen(bool on)
        {
            try
            {
                if (on) RegisterHotKey(Handle, 1, 0x4000, MarkKey); else UnregisterHotKey(Handle, 1);
                // F3 : le test de la fumee, ou la fumee enlevee et remise pour comparer.
                if (on && (engine.InLab || engine.CanClearAir)) RegisterHotKey(Handle, 2, 0x4000, HazeKey); else UnregisterHotKey(Handle, 2);
                // F4 : les images du x2, FSR ou MVFG, pour comparer au meme endroit.
                if (on && engine.CanLightFg) RegisterHotKey(Handle, 3, 0x4000, 0x73); else UnregisterHotKey(Handle, 3);
            }
            catch (Exception) { }
            if (!on && haze != null) haze.Stop();
        }

        const int HazeKey = 0x72; // F3
        Haze haze;
        int hazeStep, hazeDone;
        bool hazeBlack;

        void TestHaze()
        {
            if (haze != null) { haze.Stop(); return; }
            Rectangle screen;
            try { screen = Screen.FromHandle(GetForegroundWindow()).Bounds; } catch (Exception) { return; }
            DateTime at = DateTime.Now;
            string folder = Path.Combine(engine.Shots, "fumee", at.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
            lock (logLock) { if (log != null) log.WriteLine("CRYONIX fumee " + at.ToUniversalTime().ToString("s", CultureInfo.InvariantCulture) + "Z"); }
            hazeStep = 0; hazeBlack = false;
            var run = haze = new Haze(engine.LabFile, engine.RanFile, folder, delegate(string name)
            {
                using (var shot = new Bitmap(screen.Width, screen.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(screen.Location, Point.Empty, screen.Size);
                    using (var how = new System.Drawing.Imaging.EncoderParameters(1))
                    {
                        how.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 94L);
                        shot.Save(name, Array.Find(System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders(), delegate(System.Drawing.Imaging.ImageCodecInfo c) { return c.MimeType == "image/jpeg"; }), how);
                    }
                    // Noire pendant une coupure, c'est un resultat ; noire au repos, Windows n'a pas laisse lire l'ecran.
                    if ((name.Contains("avant") || name.Contains("normal")) && Haze.Black(shot)) hazeBlack = true;
                }
            }, delegate(int step) { Later(delegate { HazeSaid(step); }); }, 700, 500);
            Sound.Play("photo");
            var t = new Thread(delegate() { try { run.Run(); } catch (Exception x) { Oops(x); } });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        void HazeSaid(int step)
        {
            if (step > 0) { if (Haze.Views > 0 && step == Haze.Views + 1 && hazeStep != step) Sound.Play("pret"); hazeStep = step; }
            else
            {
                if (hazeStep == Haze.Steps) hazeDone++;
                haze = null;
                Sound.Play(hazeBlack ? "souci" : "pret");
            }
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && Playing) { int key = m.WParam.ToInt32(); if (key == 3) FlipFg(); else if (key != 2) Mark(); else if (engine.InLab) TestHaze(); else FlipAir(); }
            base.WndProc(ref m);
        }

        void FlipFg()
        {
            engine.LightFg = !engine.LightFg;
            engine.TellFg();
            engine.Save();
            lock (logLock) { if (log != null) log.WriteLine("CRYONIX images x2 " + (engine.LightFg ? "mvfg " : "fsr ") + DateTime.UtcNow.ToString("s", CultureInfo.InvariantCulture) + "Z"); }
            Sound.Play(engine.LightFg ? "oui" : "non");
            Invalidate();
        }

        void FlipAir()
        {
            engine.ClearAir = !engine.ClearAir;
            engine.TellAir(0);
            engine.Save();
            lock (logLock) { if (log != null) log.WriteLine("CRYONIX fumee " + (engine.ClearAir ? "enlevee " : "normale ") + DateTime.UtcNow.ToString("s", CultureInfo.InvariantCulture) + "Z"); }
            Sound.Play(engine.ClearAir ? "oui" : "non");
            Invalidate();
        }

        /// F2 pendant le jeu : une capture de l'ecran du jeu et l'heure dans le journal, pour retrouver un defaut.
        void Mark()
        {
            int n = ++marks;
            DateTime at = DateTime.Now;
            string name = at.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + ".png";
            lock (logLock) { if (log != null) log.WriteLine("CRYONIX repere " + n + " " + at.ToUniversalTime().ToString("s", CultureInfo.InvariantCulture) + "Z " + name); }
            // Avec la fumee du jeu, la liste de ses lampes en plus : elle dira laquelle est fausse.
            if (engine.CanClearAir && !engine.ClearAir) engine.TellAir((uint)(at.ToUniversalTime() - new DateTime(1970, 1, 1)).TotalSeconds);
            Rectangle r;
            try { r = Screen.FromHandle(GetForegroundWindow()).Bounds; } catch (Exception) { return; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Directory.CreateDirectory(engine.Shots);
                    using (var shot = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                    {
                        using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                        shot.Save(Path.Combine(engine.Shots, name), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Later(delegate { Sound.Play("photo"); });
                }
                catch (Exception x) { Oops(x); }
            });
            Invalidate();
        }

        static string Gb(double v) { return v.ToString("0.0", CultureInfo.CurrentCulture) + T.S(" Go", " GB"); }

        // --------------------------------------------------------- souris

        Spot Under(Point p)
        {
            var at = new PointF(p.X / scale, p.Y / scale);
            foreach (Spot s in spots) if (s.At.Contains(at)) return s;
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Spot s = Under(e.Location);
            string id = s == null ? "" : s.Id;
            Cursor = s == null ? Cursors.Default : Cursors.Hand;
            if (id != hot) { hot = id; if (id == "play" || id.StartsWith("tab:", StringComparison.Ordinal)) Sound.Play("frole"); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { hot = ""; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            showFocus = false;
            Spot s = Under(e.Location);
            if (s != null)
            {
                focus = s.Id;
                s.Click();
                Invalidate();
                return;
            }
            { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); }
        }

        protected override bool ProcessCmdKey(ref Message m, Keys key)
        {
            if (key == Keys.Tab || key == (Keys.Tab | Keys.Shift))
            {
                if (spots.Count == 0) return true;
                int at = spots.FindIndex(delegate(Spot s) { return s.Id == focus; });
                int step = key == Keys.Tab ? 1 : -1;
                focus = spots[((at < 0 ? 0 : at + step) + spots.Count) % spots.Count].Id;
                showFocus = true;
                Invalidate();
                return true;
            }
            if (key == Keys.Enter || key == Keys.Space)
            {
                Spot s = spots.Find(delegate(Spot x) { return x.Id == focus; });
                if (s != null && s.Click != null) { s.Click(); Invalidate(); }
                return true;
            }
            if (key == Keys.Escape && asked != null && !swapping) { asked = null; Invalidate(); return true; }
            if (key == Keys.Escape && page != "play") { Turn("play"); Invalidate(); return true; }
            return base.ProcessCmdKey(ref m, key);
        }

        // --------------------------------------------------------- actions

        void TrySave()
        {
            notice = null;
            try { engine.Save(); RefreshStatus(); }
            catch (Exception x) { Say(T.S("Réglages non enregistrés : ", "Settings not saved: ") + x.Message, true); }
        }

        void ChooseFolder()
        {
            if (Busy) return;
            using (var d = new FolderBrowserDialog())
            {
                d.Description = T.S("Dossier qui contient ", "Folder that contains ") + Engine.GameExe;
                if (Directory.Exists(engine.GameDir)) d.SelectedPath = engine.GameDir;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                engine.GameDir = d.SelectedPath;
                TrySave();
                if (!engine.GameFound) { notice = T.S("Ce dossier ne contient pas ", "This folder does not contain ") + Engine.GameExe + "."; RefreshStatus(); }
            }
        }

        void Open(string path)
        {
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path)) Directory.CreateDirectory(path);
                Process.Start(path);
            }
            catch (Exception x) { notice = x.Message; Invalidate(); }
        }

        void Shortcut()
        {
            try
            {
                string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Cryonix.lnk");
                Type type = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(type);
                object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { file });
                Type kind = link.GetType();
                kind.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { Application.ExecutablePath });
                kind.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { engine.Root });
                kind.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
                notice = T.S("Raccourci créé sur le bureau.", "Shortcut created on the desktop.");
            }
            catch (Exception x) { notice = T.S("Raccourci impossible : ", "Could not create the shortcut: ") + x.Message; }
            Invalidate();
        }

        static bool EngineRuns() { return Process.GetProcessesByName("vodka").Length > 0; }

        void Run(ProcessStartInfo info, string logFile, string head)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(logFile));
            log = new StreamWriter(logFile, false, new UTF8Encoding(false));
            log.AutoFlush = true;
            log.WriteLine(head);
            log.WriteLine(info.Arguments);
            var p = new Process();
            p.StartInfo = info;
            p.EnableRaisingEvents = true;
            p.OutputDataReceived += delegate(object o, DataReceivedEventArgs a) { Heard(a.Data); };
            p.ErrorDataReceived += delegate(object o, DataReceivedEventArgs a) { Heard(a.Data); };
            p.Exited += delegate { Later(Ended); };
            child = p;
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }

        void Start(bool prepare)
        {
            if (Busy) return;
            notice = null;
            if (EngineRuns())
            {
                notice = T.S("Le jeu tourne déjà. Ferme-le d'abord.", "The game is already running. Close it first.");
                RefreshStatus();
                return;
            }
            try
            {
                Bench.Clean(engine.Root);
                engine.ImportVodka(Engine.VodkaData);
                engine.ApplyProfile();
                engine.UseEngine();
                Directory.CreateDirectory(engine.Cache);
                string head = "Cryonix " + Engine.Version + " | " + engine.Card + " | " + engine.ProfileId + " | gtx16=" + engine.SoftRt + " rtx=" + engine.Rtx + " int8=" + engine.InInt8 + " auto=" + engine.AutoDetail + " fg=" + engine.FrameGen + " essai=" + (engine.HasTrial && engine.Sharp) + " fumee=" + engine.InLab + " air=" + (engine.CanClearAir ? engine.ClearAir ? "enleve" : "normal" : "-") + " rapide=" + (engine.Quick ? "oui" : "non") + " moteur=" + engine.Motor;
                preparing = prepare;
                nothing = false;
                meter = new Meter();
                try { meter.Feed(head); } catch (Exception x) { Oops(x); }
                if (!prepare) history.KeepLog(engine.Log);
                if (!prepare) { try { engine.CopySaves(); } catch (Exception x) { Oops(x); } }
                Run(engine.Command(prepare), prepare ? Path.Combine(Path.GetDirectoryName(engine.Log), "preparation.log") : engine.Log, head);
                Say(prepare ? T.S("Préparation des shaders. Tu peux laisser tourner.", "Preparing shaders. You can leave it running.")
                            : T.S("Le jeu tourne.", "The game is running."), false);
                if (!prepare && engine.Discord) { discordSays = ""; quiet = 0; played = history.Played(); presence = new Presence(engine.DiscordId, child.Id, DateTime.Now); }
                if (!prepare) { hazeDone = 0; marks = toMake = 0; minutes = -1; waited = false; Listen(true); }
                Sound.Play("lance");
                burst = engine.Animate ? 1 : 0;
                // Le jeu est deja lance : la fenetre attend seulement la fin de la lumiere pour se reduire.
                if (!prepare && !engine.StayOpen) Soon(engine.Animate ? 1400 : 10, delegate { if (Playing) WindowState = FormWindowState.Minimized; });
            }
            catch (Exception x) { Failed(T.S("Lancement impossible : ", "Could not start: ") + x.Message); }
            Invalidate();
        }

        static void Soon(int ms, Action what)
        {
            var t = new System.Windows.Forms.Timer();
            t.Interval = ms;
            t.Tick += delegate { t.Stop(); t.Dispose(); what(); };
            t.Start();
        }

        /// Le numero est pris dans le presse-papiers : rien a taper, et seuls 17 a 20 chiffres sont acceptes.
        void FlipDiscord()
        {
            string copied = "";
            try { copied = Presence.IdIn(Clipboard.GetText()); } catch (Exception) { }
            if (engine.Discord) { engine.Discord = false; return; }
            if (copied.Length > 0) engine.DiscordId = copied;
            if (engine.DiscordId.Length > 0) { engine.Discord = true; discordSays = ""; notice = null; return; }
            notice = T.S("Sur la page Discord : New Application, copie l'Application ID, puis réactive ce bouton.", "On the Discord page: New Application, copy the Application ID, then switch this on again.");
            try { Process.Start("https://discord.com/developers/applications"); } catch (Exception) { }
        }

        void Failed(string why)
        {
            if (presence != null) { presence.Close(); presence = null; }
            Listen(false);
            child = null;
            preparing = building = stopping = false;
            CloseLog();
            Sound.Play("souci");
            burst = 0;
            notice = why;
            RefreshStatus();
        }

        void Measure()
        {
            if (Busy) return;
            notice = null;
            if (EngineRuns()) { notice = T.S("Ferme le jeu avant la mesure.", "Close the game before the benchmark."); RefreshStatus(); return; }
            var mine = new Bench(engine);
            if (MessageBox.Show(this, string.Format(T.S("Le jeu va se lancer {0} fois et rouler tout seul, pendant environ {1} minutes. Ne touche pas au PC et ferme les autres programmes.\n\nLa première fois, Cryonix télécharge VIrage 0.7.3 (7 Mo) sur GitHub. Tes sauvegardes ne sont pas utilisées.\n\nCommencer ?",
                "The game will start {0} times and drive by itself, for about {1} minutes. Leave the PC alone and close other programs.\n\nThe first time, Cryonix downloads VIrage 0.7.3 (7 MB) from GitHub. Your saves are not used.\n\nStart?"), mine.Steps, mine.Steps * 6),
                "Cryonix", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
            page = "play";
            bench = mine;
            Say(T.S("Préparation de la mesure.", "Getting the benchmark ready."), false);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string why = "";
                try { engine.CopySaves(); mine.Prepare(); } catch (Exception x) { why = x.Message; }
                Later(delegate { if (closing) Close(); else if (stopping || why.Length > 0) Measured(why); else Lap(); });
            });
            Invalidate();
        }

        void Lap()
        {
            try
            {
                Run(bench.Command(), Path.Combine(engine.Root, "logs", "mesure.log"), "Cryonix " + Engine.Version + " | mesure " + bench.Step);
                Say(T.S("Trajet ", "Run ") + bench.Step + T.S(" sur ", " of ") + bench.Steps + T.S(". Ne touche pas au PC.", ". Leave the PC alone."), false);
                WindowState = FormWindowState.Minimized;
            }
            catch (Exception x) { child = null; CloseLog(); Measured(x.Message); }
        }

        void Measured(string why)
        {
            notice = stopping ? T.S("Mesure arrêtée.", "Benchmark stopped.") : why.Length > 0 ? T.S("Mesure impossible : ", "Benchmark failed: ") + why : bench.Says();
            Sound.Play(why.Length > 0 || stopping ? "souci" : "pret");
            bench = null;
            stopping = false;
            status = "";
            WindowState = FormWindowState.Normal;
            RefreshStatus();
            Invalidate();
        }

        void Build()
        {
            if (Busy) return;
            notice = null;
            if (EngineRuns()) { notice = T.S("Ferme le jeu avant la mise à jour.", "Close the game before updating."); RefreshStatus(); return; }
            try
            {
                building = true;
                buildLine = "";
                Run(builder.Command(), builder.Log, "Cryonix " + Engine.Version + " | moteur");
                Say(T.S("Compilation du moteur. Laisse Cryonix ouvert.", "Building the engine. Leave Cryonix open."), false);
            }
            catch (Exception x) { Failed(T.S("Mise à jour impossible : ", "Could not update: ") + x.Message); }
            Invalidate();
        }

        static readonly Regex Progress = new Regex(@"^\s*PROGRESS (\d+)/(\d+)");
        int lastSaid;
        volatile bool nothing;
        void Heard(string line)
        {
            if (line == null) return;
            lock (logLock) { if (log != null) log.WriteLine(line); }
            if (building)
            {
                string t = line.Trim();
                if (t.StartsWith("Compiling ", StringComparison.Ordinal) || t.StartsWith("Finished ", StringComparison.Ordinal) || t.StartsWith("error", StringComparison.Ordinal))
                    Later(delegate { buildLine = t.Length > 90 ? t.Substring(0, 90) : t; Invalidate(); });
                return;
            }
            if (bench != null) return;
            if (!preparing) { try { meter.Feed(line); } catch (Exception x) { Oops(x); } return; }
            if (line.StartsWith("prepared     0/0", StringComparison.Ordinal)) nothing = true;
            Match m = Progress.Match(line);
            if (!m.Success || unchecked(Environment.TickCount - lastSaid) < 400) return;
            lastSaid = Environment.TickCount;
            string text = T.S("Préparation des shaders : ", "Preparing shaders: ") + m.Groups[1].Value + " / " + m.Groups[2].Value;
            Later(delegate { if (Busy && preparing) Say(text, false); });
        }

        void CloseLog() { lock (logLock) { if (log != null) { log.Dispose(); log = null; } } }

        void Ended()
        {
            int code = 0;
            Listen(false);
            if (presence != null) { presence.Close(); presence = null; }
            try { child.WaitForExit(); code = child.ExitCode; } catch (Exception) { }
            child.Dispose();
            child = null;
            bool asked = stopping, prepared = preparing, built = building;
            stopping = preparing = building = false;
            CloseLog();
            if (bench != null)
            {
                stopping = asked;
                if (closing) { Close(); return; }
                try { if (!asked) bench.Done(code); } catch (Exception x) { bench.Problem = x.Message; }
                if (!asked && bench.More) Lap(); else Measured(bench.Problem);
                return;
            }
            if (!prepared && !built)
            {
                try { Session s = meter.Done(); if (s != null) { history.Add(s); history.Keep(s, meter.Curve()); } } catch (Exception x) { Oops(x); }
                ReadStory();
            }
            if (closing) { Close(); return; }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (built)
            {
                if (code == 0)
                {
                    try
                    {
                        string which = builder.Install();
                        updateReady = false;
                        if (which == "0.9.0") { engine.Trial90 = true; engine.Lab = false; }
                        else if (which == "0.8.1") { engine.Next = true; engine.Trial90 = engine.Lab = false; }
                        else { engine.Lab = true; engine.Trial90 = false; }
                        engine.Save();
                        notice = which.Length > 0 ? T.S("Moteur " + which + " activé. Pour revenir à l'ancien : Réglages, Moteur.", "Engine " + which + " is on. To go back: Settings, Engine.")
                            : T.S("Test de la fumée activé. Tu peux le couper dans Réglages.", "Haze test is on. You can turn it off in Settings.");
                    }
                    catch (Exception x) { notice = T.S("Moteur compilé, mais pas installé : ", "Engine built but not installed: ") + x.Message; }
                }
                else if (!asked) notice = T.S("La mise à jour a échoué. L'ancien moteur reste en place. Détails : moteur.log", "The update failed. The old engine is still in place. Details: moteur.log");
            }
            else if (prepared && nothing) notice = T.S("Aucun shader trouvé dans ce dossier du jeu.", "No shaders found in this game folder.");
            else if (code != 0 && !asked)
                notice = (prepared ? T.S("La préparation s'est arrêtée", "Preparation stopped") : T.S("Le jeu s'est arrêté", "The game stopped"))
                    + " (0x" + code.ToString("X8") + "). " + T.S("Le détail est dans Réglages, Dossiers.", "Details are in Settings, Folders.");
            else if (!prepared && hazeBlack) notice = T.S("Test de la fumée : Windows n'a pas pu photographier le jeu.", "Haze test: Windows could not photograph the game.");
            else if (!prepared && hazeDone > 0) notice = T.S("Test de la fumée terminé. Les images sont dans Réglages, Dossiers.", "Haze test done. The pictures are in Settings, Folders.");
            else if (!prepared && marks > 0) notice = marks + (marks == 1 ? T.S(" capture prise avec F2 : Réglages, Dossiers.", " screenshot taken with F2: Settings, Folders.") : T.S(" captures prises avec F2 : Réglages, Dossiers.", " screenshots taken with F2: Settings, Folders."));
            if (built || prepared || (code != 0 && !asked)) Sound.Play(code == 0 ? "pret" : "souci");
            status = "";
            RefreshStatus();
            Invalidate();
        }

        void Stop()
        {
            if (!Busy || stopping) return;
            if (Playing && MessageBox.Show(this, T.S("Arrêter le jeu ? La partie non sauvegardée sera perdue.", "Stop the game? Unsaved progress will be lost."),
                "Cryonix", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (!Busy) return;
            stopping = true;
            Invalidate();
            try
            {
                // La mesure a lance le jeu elle-meme : il s'arrete avec elle.
                if (bench != null && child != null) using (Process p = Process.Start(new ProcessStartInfo("taskkill", "/T /F /PID " + child.Id) { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(10000);
                else if (child != null) child.Kill();
            }
            catch (Exception) { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Le journal passe par ce lanceur : il reste donc reduit tant que le jeu tourne.
            if (Busy && !closing && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (Playing) WindowState = FormWindowState.Minimized;
                else { closing = true; Stop(); }
                return;
            }
            base.OnFormClosing(e);
        }
    }

    // ----------------------------------------------------------- controles

    static class SelfTest
    {
        static string Frame(Stream s, out int op)
        {
            var h = new byte[8];
            for (int at = 0, n; at < 8; at += n) if ((n = s.Read(h, at, 8 - at)) == 0) { op = -1; return ""; }
            op = BitConverter.ToInt32(h, 0);
            var b = new byte[BitConverter.ToInt32(h, 4)];
            for (int at = 0, n; at < b.Length; at += n) if ((n = s.Read(b, at, b.Length - at)) == 0) break;
            return Encoding.UTF8.GetString(b);
        }
        static void Reply(Stream s, int op, string json)
        {
            byte[] b = Encoding.UTF8.GetBytes(json);
            s.Write(BitConverter.GetBytes(op), 0, 4); s.Write(BitConverter.GetBytes(b.Length), 0, 4); s.Write(b, 0, b.Length);
        }

        static void Curves(string app)
        {
            string box = Path.Combine(app, "courbes"), logs = Path.Combine(box, "logs", "sessions");
            Directory.CreateDirectory(logs);
            var text = new StringBuilder("Cryonix 2.3.0 | GTX | equilibre | moteur=0.8.1\n");
            for (int i = 0; i < 600; i++)
            {
                string at = new DateTime(2026, 12, 20, 12, 0, 0).AddSeconds(i * 5).ToString("s", CultureInfo.InvariantCulture) + ".000000Z";
                text.Append(at + "  INFO larp_gpu::host: " + (i % 2 == 0 ? "20.0" : "24.0") + " fps, 40 ms/frame, 5000 draws/frame; (0 being made)\n");
                if (i >= 400 && i < 440) text.Append(at + "  WARN larp_gpu::host: hitch: frame interval exceeded threshold dt_ms=" + (i == 420 ? "312.0" : "120.5") + " present\n");
            }
            File.WriteAllText(Path.Combine(logs, "a.log"), text.ToString());
            var h = new History(box);
            Session one = Meter.Read(Path.Combine(logs, "a.log"));
            h.Add(one);
            h.Add(Session.Load("2026-12-01T10:00:00;900;20;15;9;900;equilibre;1.0"));
            Is(h.Recover() == 1 && h.Recover() == 0 && h.Curve(h.All[1]) == null, "retrouve le graphique dans l'ancien journal, une seule fois");
            Curve c = h.Curve(one);
            int from, count;
            Is(c.Fps.Length == 600 && c.Cuts.Count == 40 && one.Cuts == 40 && c.Longest == 312 && c.Cuts[0].Key == 2005, "garde chaque coupure a sa place");
            Is(c.Worst(out from, out count) && from == 1800 && count == 40, "trouve le pire moment");
            Is(Cryonix.Curve.Load("fps\ncoupures\n") == null && Cryonix.Curve.Load("") == null, "un graphique vide est ignore");

            Is(Marshal.SizeOf(typeof(Checkup.DevMode)) == 220, "structure d'ecran de Windows");
            List<Check> good = Checkup.Card("NVIDIA GeForce GTX 1660", "617.14, 16, 16, 640, 6144, 41\r\n"), bad = Checkup.Card("NVIDIA GeForce GTX 1660", "617.14, 4, 16, 1900, 6144, [N/A]");
            Is(good.Count == 2 && good[0].Mark == Grade.Good && good[0].Says.Contains("617.14") && good[1].Mark == Grade.Good, "carte en forme");
            Is(bad[0].Mark == Grade.Warn && bad[0].Says.Contains("\u00d74") && bad[1].Mark == Grade.Warn, "carte bridee et memoire deja prise");
            Is(Checkup.Card("AMD", "").Count == 1 && Checkup.Card("AMD", "erreur").Count == 1, "sans outil NVIDIA, pas d'avis invente");
            Is(Checkup.Memory(9, "").Mark == Grade.Good && Checkup.Memory(5, "Chrome").Fix.Contains("Chrome") && Checkup.Reserve(12).Mark == Grade.Warn && Checkup.Reserve(27).Mark == Grade.Good, "avis sur la memoire");
            Is(Checkup.Disk("G:\\", 100, 1).Mark == Grade.Note && Checkup.Disk("G:\\", 100, 0).Mark == Grade.Good && Checkup.Disk("G:\\", 4, 0).Mark == Grade.Warn, "avis sur le disque");
            Is(Checkup.Screen(1920, 1080, 60, 144).Mark == Grade.Note && Checkup.Screen(1920, 1080, 60, 60).Mark == Grade.Good && Checkup.Power("a1841308-3541-4fab-bc81-f71556f20b4a").Mark == Grade.Warn, "avis sur l'ecran et l'alimentation");
        }

        /// Un faux Discord repond sur la machine : poignee de main, activite, ping, coupure, refus.
        static void FakeDiscord()
        {
            var door = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            door.Start();
            int port = ((System.Net.IPEndPoint)door.LocalEndpoint).Port, op;
            Func<Stream> call = delegate { return new System.Net.Sockets.TcpClient("127.0.0.1", port).GetStream(); };
            var me = new Presence("1234567890123456789", 4242, new DateTime(2026, 12, 20, 6, 0, 0, DateTimeKind.Utc), call, 250);
            Stream s = door.AcceptTcpClient().GetStream();
            string hello = Frame(s, out op);
            Is(op == 0 && hello == "{\"v\":1,\"client_id\":\"1234567890123456789\"}", "se presente a Discord");
            Reply(s, 1, "{\"cmd\":\"DISPATCH\",\"data\":{\"v\":1},\"evt\":\"READY\"}");
            me.Art = Presence.Names("[{\"id\":\"1\",\"type\":1,\"name\":\"jeu\"},{\"id\":\"2\",\"type\":1,\"name\":\"cryonix\"}]");
            me.Show("En \"jeu\"", "10 h 30 de jeu au total", true, "GTX 1660");
            string act = Frame(s, out op);
            Is(op == 1 && act.Contains("\"pid\":4242") && act.Contains("En \\\"jeu\\\"") && act.Contains("\"start\":1797746400"), "annonce la partie");
            Is(act.Contains("\"name\":\"Grand Theft Auto VI\"") && act.Contains("\"large_image\":\"jeu\",\"large_text\":\"GTX 1660\",\"small_image\":\"cryonix\""), "avec ses images");
            Reply(s, 1, "{\"cmd\":\"SET_ACTIVITY\",\"data\":{},\"evt\":null}");
            Reply(s, 3, "{\"a\":1}");
            string pong = Frame(s, out op);
            Is(op == 4 && pong == "{\"a\":1}" && me.Status == "ok", "repond a Discord");
            me.Show("Menu", "", false, "");
            string cold = Frame(s, out op);
            Is(cold.Contains("\"Menu\"") && !cold.Contains("assets") && !cold.Contains("\"state\""), "ne demande pas une image absente");
            Reply(s, 1, "{\"cmd\":\"SET_ACTIVITY\",\"data\":{\"code\":4000,\"message\":\"child name fails\"},\"evt\":\"ERROR\"}");
            string simple = Frame(s, out op);
            Is(simple.Contains("\"Menu\"") && !simple.Contains("\"name\""), "refait un statut simple si Discord refuse le complet");
            me.Show("En jeu", "10 h 30 de jeu au total", true, "");
            Frame(s, out op);
            s.Dispose();
            s = door.AcceptTcpClient().GetStream();
            Frame(s, out op);
            Reply(s, 1, "{\"evt\":\"READY\"}");
            Is(Frame(s, out op).Contains("10 h 30"), "se reconnecte si Discord redemarre");
            me.Close();
            Is(Frame(s, out op).Contains("\"activity\":null"), "efface le statut a la fin");
            var bad = new Presence("1234567890123456780", 1, DateTime.Now, call, 250);
            s = door.AcceptTcpClient().GetStream();
            Frame(s, out op);
            Reply(s, 2, "{\"code\":4000,\"message\":\"Invalid Client ID\"}");
            for (int i = 0; i < 50 && bad.Status.Length == 0; i++) Thread.Sleep(50);
            Is(bad.Status == "Invalid Client ID", "dit pourquoi Discord refuse");
            bad.Close();
            door.Stop();
        }

        static int failed;
        static void Is(bool ok, string what)
        {
            Console.WriteLine((ok ? "ok    " : "ECHEC ") + what);
            if (!ok) failed++;
        }

        public static int Run()
        {
            string root = Path.Combine(Path.GetTempPath(), "cryonix-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                Is(Pc.IsGtx16("NVIDIA GeForce GTX 1660") && Pc.IsGtx16("NVIDIA GeForce GTX 1650 SUPER") && Pc.IsGtx16("NVIDIA GeForce GTX 1660 Ti"), "reconnait les GTX 16");
                Is(!Pc.IsGtx16("NVIDIA GeForce RTX 3060 Ti") && !Pc.IsGtx16("NVIDIA GeForce GTX 1060 6GB") && !Pc.IsGtx16(null), "ignore les autres cartes");
                Is(Bench.Fps("{\"fps_mean\": 30.0, \"fps_mean_of_passes\": 21.37}") == 21.37 && Bench.Fps("{}") == 0, "lit le resultat de la mesure");
                Is(Engine.Quote(@"G:\") == "\"G:\\\\\"" && Engine.Quote(@"G:\mon jeu") == "\"G:\\mon jeu\"", "chemins entre guillemets");

                string game = Path.Combine(root, "jeu");
                Directory.CreateDirectory(game);
                File.WriteAllText(Path.Combine(game, Engine.GameExe), "");
                File.WriteAllText(Path.Combine(root, "launcher-config.json"), "{\"paths\":{\"gameDir\":\"" + game.Replace("\\", "\\\\") + "\"}}");
                var e = new Engine(root);
                Is(e.GameDir == game && e.GameFound, "reprend le dossier choisi dans Vodka");

                Directory.CreateDirectory(Path.GetDirectoryName(e.SettingsFile));
                File.WriteAllText(e.SettingsFile, "; note\n[picture]\ngamma = 1.1\nupscaler = fsr\n\n[untested]\ndirectional_shadow_quality = low\n");
                e.Gtx16 = "on";
                e.ApplyProfile();
                string text = File.ReadAllText(e.SettingsFile);
                Is(text.Contains("; note") && text.Contains("gamma = 1.1"), "garde les autres reglages");
                Is(!Regex.IsMatch(text, @"(?m)^directional_shadow_quality"), "retire les ombres du soleil sur Bas");
                Is(text.Contains("draw_scale = 80%") && text.Contains("upscaler = xess") && !text.Contains("upscaler = fsr"), "ecrit le profil");
                Is(Regex.Matches(text, @"(?m)^\[picture\]").Count == 1, "une seule section picture");
                Is(text.IndexOf("draw_scale", StringComparison.Ordinal) < text.IndexOf("[untested]", StringComparison.Ordinal), "dans la bonne section");
                Is(File.Exists(e.SettingsFile + ".bak"), "garde une copie d'avant");

                File.WriteAllText(e.SettingsFile, text.Replace("crowd_density = 65%", "crowd_density = 10%"));
                e.ApplyProfile();
                Is(File.ReadAllText(e.SettingsFile).Contains("crowd_density = 10%"), "ne remplace pas un choix fait en jeu");
                var again = new Engine(root);
                again.Gtx16 = "on";
                again.ProfileId = "fluide";
                again.ApplyProfile();
                Is(File.ReadAllText(e.SettingsFile).Contains("crowd_density = 50%"), "un nouveau profil s'applique");

                Environment.SetEnvironmentVariable("LARP_LEFTOVER", "1");
                var run = again.Command(false);
                Is(run.EnvironmentVariables["LARP_SOFT_RT"] == "1" && run.EnvironmentVariables["LARP_DYN_LOD"] == "24,28,0.5,0.7", "variables du jeu");
                Is(!run.EnvironmentVariables.ContainsKey("LARP_LEFTOVER"), "efface les restes");
                Is(run.EnvironmentVariables.ContainsKey("LARP_CARD_TIMES") == Application.ExecutablePath.Contains("Cryonix-mesure"), "mesure de la carte : seulement avec Cryonix-mesure.exe");
                Is(run.EnvironmentVariables.ContainsKey("LARP_PRELUDE_UPLOADS") == Application.ExecutablePath.Contains("mesure-envois"), "envois dans la file du dessin : seulement avec Cryonix-mesure-envois.exe");
                again.Card = "NVIDIA GeForce GTX 1660";
                Is(again.Command(false).Arguments.EndsWith(" --execute --console series-s --stream-budget 1000 -- -skipToIIS"), "limite les textures sur GTX 1660");
                again.ProfileId = "beau";
                Is(!again.Command(false).Arguments.Contains("stream-budget"), "pas de limite avec Beau");
                again.ProfileId = "fluide";
                again.Card = "NVIDIA GeForce GTX 1650";
                Is(!again.Command(false).Arguments.Contains("stream-budget"), "pas de limite sur GTX 1650");
                again.Gtx16 = "off"; again.AutoDetail = false;
                run = again.Command(false);
                Is(!run.EnvironmentVariables.ContainsKey("LARP_SOFT_RT") && !run.EnvironmentVariables.ContainsKey("LARP_DYN_LOD"), "mode GTX 16 coupe sur les autres cartes");
                var names = new List<string>();
                foreach (string key in again.Command(false).EnvironmentVariables.Keys) names.Add(key);
                Is(names.Contains("LARP_GAME_DIR"), "les variables gardent leurs majuscules");

                // ---- mises a jour signees
                {
                    string up = Path.Combine(root, "maj-test"), rida = Path.Combine(up, "rida"), pote2 = Path.Combine(up, "pote"), web = Path.Combine(up, "github");
                    Directory.CreateDirectory(rida); Directory.CreateDirectory(pote2);
                    string priv, pub;
                    using (var rsa = new System.Security.Cryptography.RSACryptoServiceProvider(2048)) { rsa.PersistKeyInCsp = false; priv = rsa.ToXmlString(true); pub = rsa.ToXmlString(false); }
                    string keyDir = Path.Combine(up, "cle"); Directory.CreateDirectory(keyDir);
                    string keyFile = Path.Combine(keyDir, "prive.xml"); File.WriteAllText(keyFile, priv);
                    string riSelf = Path.Combine(rida, "Cryonix.exe");
                    File.WriteAllText(riSelf, "cryonix 2.6.0"); File.WriteAllText(Path.Combine(rida, "vodka-081.exe"), "moteur A"); File.WriteAllText(Path.Combine(rida, "vodka-stable.exe"), "secours");
                    File.WriteAllText(Path.Combine(rida, "cryonix.ini"), "discord_id = 123");
                    string pubDir = Path.Combine(up, "a-publier");
                    string pub1 = Updater.Publish(rida, riSelf, keyFile, pubDir, "Premiere version", "2.6.0");
                    var names1 = new List<string>(); foreach (string f in Directory.GetFiles(pub1)) names1.Add(Path.GetFileName(f));
                    names1.Sort();
                    Is(string.Join(",", names1.ToArray()) == "Cryonix.exe,manifest.sig,manifest.txt,vodka-081.exe,vodka-stable.exe", "publie seulement Cryonix, les moteurs et le manifeste signe");
                    Manifest m1 = Manifest.Parse(File.ReadAllText(Path.Combine(pub1, "manifest.txt")));
                    Is(m1.Version == "2.6.0" && m1.Shaders && m1.Files.Count == 3 && m1.Notes == "Premiere version", "manifeste lisible");
                    Is(Updater.Verify(File.ReadAllBytes(Path.Combine(pub1, "manifest.txt")), File.ReadAllText(Path.Combine(pub1, "manifest.sig")), pub), "signature valide");
                    Action<string, string> put = delegate(string from, string tag)
                    {
                        string rel = Path.Combine(web, "download", "v" + tag); Directory.CreateDirectory(rel);
                        string latest = Path.Combine(web, "latest", "download"); Directory.CreateDirectory(latest);
                        foreach (string f in Directory.GetFiles(from)) { File.Copy(f, Path.Combine(rel, Path.GetFileName(f)), true); File.Copy(f, Path.Combine(latest, Path.GetFileName(f)), true); }
                    };
                    put(pub1, "2.6.0");
                    string poSelf = Path.Combine(pote2, "Cryonix.exe");
                    File.WriteAllText(poSelf, "cryonix 2.5.0"); File.WriteAllText(Path.Combine(pote2, "vodka-081.exe"), "moteur ancien"); File.WriteAllText(Path.Combine(pote2, "vodka-stable.exe"), "secours");
                    var u = new Updater(pote2, poSelf); u.Base = new Uri(web).AbsoluteUri; u.Key = pub; u.Mine = "2.5.0";
                    Is(u.Check() && u.Found.Version == "2.6.0", "voit la nouvelle version signee");
                    var same = new Updater(pote2, poSelf); same.Base = u.Base; same.Key = pub; same.Mine = "2.6.0";
                    Is(!same.Check() && same.Found == null, "rien a proposer quand on est a jour");
                    string otherPub; using (var rsa = new System.Security.Cryptography.RSACryptoServiceProvider(2048)) { rsa.PersistKeyInCsp = false; otherPub = rsa.ToXmlString(false); }
                    var wrongKey = new Updater(pote2, poSelf); wrongKey.Base = u.Base; wrongKey.Key = otherPub; wrongKey.Mine = "2.5.0";
                    Is(!wrongKey.Check(), "refuse une version signee par une autre cle");
                    // fichier pirate sur GitHub : le manifeste reste bon, le fichier non
                    string evil = Path.Combine(web, "download", "v2.6.0", "vodka-081.exe");
                    File.WriteAllText(evil, "moteur pirate");
                    string why = u.Install();
                    Is(why != null && File.ReadAllText(Path.Combine(pote2, "vodka-081.exe")) == "moteur ancien" && File.ReadAllText(poSelf) == "cryonix 2.5.0" && !u.CanUndo, "fichier modifie : refuse, rien de change");
                    File.Copy(Path.Combine(pub1, "vodka-081.exe"), evil, true);
                    Is(u.Install() == null && File.ReadAllText(poSelf) == "cryonix 2.6.0" && File.ReadAllText(Path.Combine(pote2, "vodka-081.exe")) == "moteur A"
                        && File.ReadAllText(Path.Combine(pote2, "vodka-stable.exe")) == "secours" && !File.Exists(Path.Combine(pote2, "cryonix.ini")), "installe Cryonix et le moteur, rien d'autre");
                    Is(u.CanUndo && u.UndoVersion == "2.5.0" && File.ReadAllText(Path.Combine(pote2, "maj", "avant", "Cryonix.exe")) == "cryonix 2.5.0", "garde la version d'avant");
                    Is(u.Undo() == null && File.ReadAllText(poSelf) == "cryonix 2.5.0" && File.ReadAllText(Path.Combine(pote2, "vodka-081.exe")) == "moteur ancien", "revient a la version d'avant");
                    var after = new Updater(pote2, poSelf); after.Mine = "2.5.0";
                    Is(after.CanUndo && File.ReadAllText(Path.Combine(pote2, "maj", "avant", "Cryonix.exe")) == "cryonix 2.6.0", "et peut revenir a la nouvelle");
                    File.Copy(Path.Combine(pubDir, "derniere.txt"), Path.Combine(keyDir, "derniere.txt"), true);
                    // deuxieme version : seul Cryonix change, le moteur n'est pas renvoye
                    File.WriteAllText(riSelf, "cryonix 2.6.1");
                    string pub2 = Updater.Publish(rida, riSelf, keyFile, pubDir, "", "2.6.1");
                    Manifest m2 = Manifest.Parse(File.ReadAllText(Path.Combine(pub2, "manifest.txt")));
                    Manifest.Item eng = m2.Files.Find(delegate(Manifest.Item f) { return f.Name == "vodka-081.exe"; });
                    Is(!m2.Shaders && eng.From == "2.6.0" && !File.Exists(Path.Combine(pub2, "vodka-081.exe")) && File.Exists(Path.Combine(pub2, "Cryonix.exe")), "moteur inchange : pas renvoye, pas de shaders");
                    put(pub2, "2.6.1");
                    // depuis GitHub : pas de moteur sur place, manifeste precedent verifie
                    string gitKey = Path.Combine(up, "cle-git"), gitRoot = Path.Combine(up, "git-vide"); Directory.CreateDirectory(gitKey); Directory.CreateDirectory(gitRoot);
                    string gitKeyFile = Path.Combine(gitKey, "prive.xml"); File.WriteAllText(gitKeyFile, priv);
                    File.Copy(Path.Combine(pub2, "manifest.txt"), Path.Combine(gitKey, "derniere.txt")); File.Copy(Path.Combine(pub2, "manifest.sig"), Path.Combine(gitKey, "derniere.sig"));
                    string gitOut = Updater.Publish(gitRoot, riSelf, gitKeyFile, Path.Combine(up, "git-out"), "", "2.6.2");
                    Manifest m3 = Manifest.Parse(File.ReadAllText(Path.Combine(gitOut, "manifest.txt")));
                    Is(m3.Files.Count == 3 && !m3.Shaders && m3.Files.FindAll(delegate(Manifest.Item f) { return f.From == "2.6.0"; }).Count == 2, "GitHub garde les moteurs deja publies");
                    File.AppendAllText(Path.Combine(gitKey, "derniere.txt"), "# faux");
                    bool badLast = false;
                    try { Updater.Publish(gitRoot, riSelf, gitKeyFile, Path.Combine(up, "git-out"), "", "2.6.3"); } catch (InvalidDataException) { badLast = true; }
                    Is(badLast, "refuse un manifeste precedent mal signe");
                    var u2 = new Updater(pote2, poSelf); u2.Base = u.Base; u2.Key = pub; u2.Mine = "2.5.0";
                    Is(u2.Check() && u2.Install() == null && File.ReadAllText(poSelf) == "cryonix 2.6.1" && File.ReadAllText(Path.Combine(pote2, "vodka-081.exe")) == "moteur A", "un pote en retard recupere le moteur de la version d'avant");
                    // le moteur 0.9.0 : un ancien Cryonix saute sa ligne, le nouveau vient le chercher
                    File.Copy(Path.Combine(pubDir, "derniere.txt"), Path.Combine(keyDir, "derniere.txt"), true);
                    File.WriteAllText(riSelf, "cryonix 2.7.1"); File.WriteAllText(Path.Combine(rida, "vodka-090.exe"), "moteur 090");
                    string pub4 = Updater.Publish(rida, riSelf, keyFile, pubDir, "", "2.7.1"), text4 = File.ReadAllText(Path.Combine(pub4, "manifest.txt"));
                    Is(text4.Contains("\nplus vodka-090.exe ") && !text4.Contains("file vodka-090.exe") && Manifest.Parse(text4).Shaders && File.Exists(Path.Combine(pub4, "vodka-090.exe")), "publie le moteur 0.9.0 sur une ligne que l'ancien Cryonix saute");
                    put(pub4, "2.7.1");
                    File.WriteAllText(poSelf, "cryonix 2.7.1"); string backBefore = File.ReadAllText(Path.Combine(pote2, "maj", "avant", "version.txt"));
                    var u4 = new Updater(pote2, poSelf); u4.Base = u.Base; u4.Key = pub; u4.Mine = "2.7.1";
                    Is(u4.Check() && u4.Found.Files.Count == 1 && u4.Install() == null && File.ReadAllText(Path.Combine(pote2, "vodka-090.exe")) == "moteur 090"
                        && File.ReadAllText(Path.Combine(pote2, "maj", "avant", "version.txt")) == backBefore && !u4.Check(), "ajoute le moteur manquant, une seule fois, sans perdre le retour");
                    bool refused3 = false;
                    try { Manifest.Parse("version 9.9.9\nplus evil.exe " + new string('a', 64) + " 1\n"); } catch (InvalidDataException) { refused3 = true; }
                    Is(refused3, "refuse aussi un ajout inconnu");
                    bool refused = false;
                    try { Manifest.Parse("version 9.9.9\nfile ..\\evil.exe " + new string('a', 64) + " 1\n"); } catch (InvalidDataException) { refused = true; }
                    bool refused2 = false;
                    try { Manifest.Parse("version 9.9.9\nfile vodka-081.exe " + new string('a', 64) + " 1 ../x\n"); } catch (InvalidDataException) { refused2 = true; }
                    Is(refused && refused2, "refuse les fichiers et chemins inconnus");
                    Is(Updater.Compare("2.10.0", "2.9.9") > 0 && Updater.Compare("2.6.0", "2.6.0") == 0 && Updater.Compare("2.5.9", "2.6.0") < 0, "compare les versions");
                    var off = new Updater(pote2, poSelf); off.Base = "http://127.0.0.1:9/rien"; off.Key = pub; off.Mine = "2.5.0";
                    Is(!off.Check() && off.Found == null, "sans reseau : rien, sans erreur");
                    Is(Updater.Verify(Encoding.UTF8.GetBytes("x"), Updater.Sign(Encoding.UTF8.GetBytes("x"), priv), pub) && Updater.PublicKey.Contains("<Modulus>wJyu"), "la vraie cle publique est en place");
                }

                // ---- RTX : la config du pote (RTX 3070) et les autres familles
                Is(Pc.Arch("NVIDIA GeForce RTX 3070") == "ampere" && Pc.Arch("NVIDIA GeForce RTX 2060 SUPER") == "turing" && Pc.Arch("NVIDIA GeForce RTX 2050") == "ampere"
                    && Pc.Arch("NVIDIA GeForce RTX 4070") == "ada" && Pc.Arch("NVIDIA GeForce RTX 5080") == "blackwell" && Pc.Arch("NVIDIA GeForce GTX 1660") == "" && Pc.Arch(null) == "", "reconnait la famille des RTX");
                Is(Pc.Pick(new List<string> { "AMD Radeon(TM) Graphics", "NVIDIA GeForce RTX 3070" }) == "NVIDIA GeForce RTX 3070"
                    && Pc.Pick(new List<string> { "NVIDIA GeForce RTX 3070", "AMD Radeon(TM) Graphics" }) == "NVIDIA GeForce RTX 3070"
                    && Pc.Pick(new List<string> { "NVIDIA GeForce GTX 1660" }) == "NVIDIA GeForce GTX 1660" && Pc.Pick(new List<string>()) == "", "choisit la carte du jeu");
                string pote = Path.Combine(root, "pote");
                Directory.CreateDirectory(pote);
                var rtx = new Engine(pote);
                rtx.Card = "NVIDIA GeForce RTX 3070";
                rtx.GameDir = game;
                Is(rtx.Rtx && !rtx.SoftRt && !rtx.CanInt8 && !rtx.InInt8, "RTX 3070 : sans mode GTX 16, INT8 absent tant que le paquet manque");
                Directory.CreateDirectory(Path.Combine(pote, "streamline"));
                File.WriteAllText(Path.Combine(pote, "streamline", "sl.interposer.dll"), "");
                run = rtx.Command(false);
                Is(!run.EnvironmentVariables.ContainsKey("LARP_SOFT_RT") && !run.EnvironmentVariables.ContainsKey("LARP_RDNA1_AMBIENT")
                    && run.EnvironmentVariables["LARP_STREAMLINE_DIR"].EndsWith("streamline") && run.EnvironmentVariables["LARP_RT"] == "hardware"
                    && !run.EnvironmentVariables.ContainsKey("LARP_DLSS_INT8") && !run.EnvironmentVariables.ContainsKey("LARP_LAMP_AIR_FILE")
                    && !run.Arguments.Contains("stream-budget"), "RTX 3070 : vrai ray tracing, Streamline, budget du moteur");
                Directory.CreateDirectory(Path.GetDirectoryName(rtx.SettingsFile));
                File.WriteAllText(rtx.SettingsFile, "[picture]\ngamma = 1.1\n");
                rtx.ApplyProfile();
                Ini rini = Ini.Load(rtx.SettingsFile);
                Is(rini.Get("upscaler", "") == "dlss" && rini.Get("frame_generator", "") == "fsr" && rini.Get("frame_generation", "") == "2x"
                    && rini.Get("texture_detail", "") == "1 level down" && rini.Get("draw_scale", "") == "100%" && rini.Get("crowd_density", "") == "100%" && run.EnvironmentVariables["LARP_DYN_LOD"] == "28,33,0.6,1.0" && rini.Get("ray_reconstruction", "") == "off" && rini.Get("gamma", "") == "1.1"
                    && rini.Get("rt_directional_shadows", "") == "" && rini.Get("global_illumination_quality", "") == "", "RTX 3070 : DLSS, images x2 par FSR, le ray tracing du jeu");
                rtx.ProfileId = "beau";
                rtx.ApplyProfile();
                Is(Ini.Load(rtx.SettingsFile).Get("texture_detail", "") == "full", "Beau : textures pleines sur RTX");
                rtx.ProfileId = "equilibre";
                string backend = Path.Combine(pote, "dlss-int8", "dlssg_sm86", "backend");
                Directory.CreateDirectory(backend);
                File.WriteAllText(Path.Combine(pote, "dlss-int8", "dlssg_sm86.dll"), "");
                File.WriteAllText(Path.Combine(backend, "sm86_backend.dll"), "");
                Is(rtx.CanInt8 && !rtx.InInt8 && !rtx.Command(false).EnvironmentVariables.ContainsKey("LARP_DLSS_INT8"), "INT8 propose mais coupe d'abord");
                rtx.Int8 = true;
                run = rtx.Command(false);
                var prep = rtx.Command(true);
                Is(run.EnvironmentVariables["LARP_DLSS_INT8"] == "m-int8" && run.EnvironmentVariables["LARP_DLSS_INT8_FG"] == "1" && run.EnvironmentVariables["LARP_DLSS_INT8_DIR"] == rtx.Int8Dir
                    && prep.EnvironmentVariables["LARP_DLSS_INT8"] == "m-int8" && !prep.EnvironmentVariables.ContainsKey("LARP_DLSS_INT8_DIR"), "INT8 : au jeu et a la preparation des shaders");
                rtx.ApplyProfile();
                Is(Ini.Load(rtx.SettingsFile).Get("frame_generator", "") == "dlss", "INT8 : images x2 par DLSS");
                rtx.Save();
                Is(new Engine(pote).Int8, "retient le choix INT8");
                rtx.Card = "NVIDIA GeForce RTX 4070";
                Is(!rtx.CanInt8 && !rtx.Command(false).EnvironmentVariables.ContainsKey("LARP_DLSS_INT8"), "pas d'INT8 sur RTX 40");
                rtx.ApplyProfile();
                Is(Ini.Load(rtx.SettingsFile).Get("frame_generator", "") == "dlss", "RTX 40 : images x2 de DLSS");
                rtx.Card = "NVIDIA GeForce GTX 1660";
                Is(!rtx.Rtx && rtx.SoftRt && !rtx.CanInt8 && !rtx.Command(false).EnvironmentVariables.ContainsKey("LARP_DLSS_INT8"), "GTX 1660 : jamais d'INT8 ni de profil RTX");
                rtx.Card = "NVIDIA GeForce RTX 3070"; rtx.Gtx16 = "on";
                Is(!rtx.Rtx && !rtx.InInt8, "mode GTX 16 force : pas de profil RTX");

                string logs = Path.Combine(root, "logs");
                Directory.CreateDirectory(logs);
                var made = new StringBuilder("Cryonix 1.0.1 | NVIDIA GeForce GTX 1660 | equilibre | x\n");
                for (int i = 0; i < 40; i++)
                {
                    made.Append("2026-12-16T17:0" + i / 12 + ":" + (i % 12 * 5).ToString("00") + ".000000Z  INFO larp_gpu::host: " + (i < 4 ? "30.0 fps, 33.3 ms/frame (x), 83" : i % 2 == 0 ? "20.5 fps, 48.8 ms/frame (x), 6400" : "22.5 fps, 44.4 ms/frame (x), 6400") + " draws/frame; dropped per frame: 0\n");
                    if (i == 2 || i == 20 || i == 21) made.Append("2026-12-16T17:02:00.000000Z  WARN larp_gpu::host: hitch: frame interval exceeded threshold dt_ms=" + (i == 21 ? "80.0" : "150.5") + " present_ms=0.0\n");
                }
                made.Append("2026-12-16T17:03:30.000000Z  INFO larp_gpu::cardmem: card memory summary pools=Copies 1 ram_mb=5000 pc_ram_free_mb=1400 card_mb=4900 budget_mb=5100\n");
                File.WriteAllText(Path.Combine(logs, "cryonix.log"), made.ToString());
                var past = new History(root);
                past.Load();
                Is(past.All.Count == 1 && past.All[0].Seconds == 180 && past.All[0].Cuts == 1 && Math.Abs(past.All[0].Fps - 22.5) < 0.01 && past.All[0].RamMin == 1400 && past.All[0].Profile == "equilibre", "resume une session, sans les menus");
                var reread = new History(root);
                reread.Load();
                Is(reread.All.Count == 1 && reread.All[0].Save() == past.All[0].Save(), "relit l'historique");
                past.KeepLog(Path.Combine(logs, "cryonix.log"));
                Is(!File.Exists(Path.Combine(logs, "cryonix.log")) && Directory.GetFiles(Path.Combine(logs, "sessions")).Length == 1, "range les anciens journaux");

                string app = Path.Combine(root, "kit", "app"), code = Path.Combine(root, "kit", "source", "crates");
                Directory.CreateDirectory(app); Directory.CreateDirectory(code);
                File.WriteAllText(Path.Combine(root, "kit", "source", "Cargo.toml"), "");
                File.WriteAllText(Path.Combine(code, "a.rs"), "");
                File.WriteAllText(Path.Combine(app, "vodka.exe"), "ancien");
                string loose = Path.Combine(root, "kit", "Cryonix.exe"), placed = Path.Combine(app, "Cryonix.exe");
                File.WriteAllText(loose, "1.1"); File.WriteAllText(placed, "1.0");
                Is(Program.Place(loose) == placed && File.ReadAllText(placed) == "1.0" && Program.Place(placed) == null, "ne remplace pas le Cryonix deja en place");
                File.Delete(placed);
                Is(Program.Place(loose) == placed && File.ReadAllText(placed) == "1.1", "se pose a cote du moteur");
                var kit = new Builder(app + Path.DirectorySeparatorChar);
                File.SetLastWriteTimeUtc(Path.Combine(code, "a.rs"), DateTime.UtcNow.AddHours(-1));
                Is(!kit.Pending(), "moteur a jour");
                File.SetLastWriteTimeUtc(Path.Combine(code, "a.rs"), DateTime.UtcNow.AddHours(1));
                Is(kit.Pending(), "voit un moteur plus recent");
                File.SetLastWriteTimeUtc(Path.Combine(code, "a.rs"), DateTime.UtcNow.AddMinutes(-1));
                string outDir = Path.Combine(root, "kit", "build", "x86_64-pc-windows-msvc", "release");
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "vodka.exe"), "nouveau");
                kit.Install();
                Func<string, string> says = delegate(string name) { return File.ReadAllText(Path.Combine(app, name)); };
                Is(says("vodka.exe") == "ancien" && says("vodka-stable.exe") == "ancien" && says("vodka-fumee.exe") == "nouveau" && !kit.Pending(), "installe a cote du moteur stable");
                File.WriteAllText(Path.Combine(app, "vodka-essai.exe"), "nettete!");
                var pick = new Engine(app);
                Directory.CreateDirectory(Path.GetDirectoryName(pick.SettingsFile));
                File.WriteAllText(pick.SettingsFile, "[picture]\nupscaler = xess\n");
                pick.Sharp = true; pick.Lab = false; pick.UseEngine();
                Is(says("vodka.exe") == "nettete!" && Ini.Load(pick.SettingsFile).Get("upscaler_sharpening", "") == "0.4", "moteur habituel");
                pick.Lab = true; pick.UseEngine();
                Is(says("vodka.exe") == "nouveau" && File.Exists(pick.LabFile), "moteur du test de la fumee");
                pick.Lab = false; pick.UseEngine();
                Is(says("vodka.exe") == "nettete!" && !kit.Pending(), "revient au moteur habituel");
                pick.Sharp = false; pick.UseEngine();
                Is(says("vodka.exe") == "ancien", "revient au moteur stable");
                File.WriteAllText(Path.Combine(outDir, "vodka.exe"), "suivant!");
                kit.Install(); pick.Sharp = true; pick.UseEngine();
                Is(says("vodka-stable.exe") == "ancien" && says("vodka-essai.exe") == "nettete!" && says("vodka.exe") == "nettete!", "ne remplace jamais les deux autres moteurs");

                string code81 = Path.Combine(root, "kit", "source-081", "crates"), out81 = Path.Combine(root, "kit", "build-081", "x86_64-pc-windows-msvc", "release");
                Directory.CreateDirectory(code81); Directory.CreateDirectory(out81);
                File.WriteAllText(Path.Combine(root, "kit", "source-081", "Cargo.toml"), "");
                File.WriteAllText(Path.Combine(code81, "b.rs"), "");
                File.SetLastWriteTimeUtc(Path.Combine(code81, "b.rs"), DateTime.UtcNow.AddDays(-9));
                File.WriteAllText(Path.Combine(out81, "vodka.exe"), "moteur 081");
                Is(kit.Pending() && kit.Command().WorkingDirectory.EndsWith("source-081") && kit.Command().EnvironmentVariables["CARGO_TARGET_DIR"].EndsWith("build-081"), "propose la 0.8.1, compilee a part");
                Is(kit.Install() == "0.8.1" && !kit.Pending() && says("vodka-081.exe") == "moteur 081" && says("vodka-fumee.exe") == "suivant!" && says("vodka-essai.exe") == "nettete!" && says("vodka-stable.exe") == "ancien", "la pose a cote des autres");
                File.SetLastWriteTimeUtc(Path.Combine(code, "a.rs"), DateTime.UtcNow.AddMinutes(1));
                Is(kit.Pending() && kit.Command().WorkingDirectory.EndsWith("source"), "propose le moteur du test quand lui seul a change");
                File.WriteAllText(Path.Combine(outDir, "vodka.exe"), "test 2");
                bool was081 = kit.Install() == "0.8.1";
                File.SetLastWriteTimeUtc(Path.Combine(code, "a.rs"), DateTime.UtcNow.AddMinutes(-5));
                Is(!was081 && says("vodka-fumee.exe") == "test 2" && says("vodka-081.exe") == "moteur 081" && !kit.Pending(), "sans toucher a la 0.8.1");
                Is(pick.Cache.EndsWith("cache") && !pick.Command(true).Arguments.Contains("series-s"), "sans elle, rien ne change");
                pick.Next = true; pick.Lab = true; pick.UseEngine();
                Is(says("vodka.exe") == "moteur 081" && pick.Cache.EndsWith("cache-081") && pick.Command(false).EnvironmentVariables["LARP_CACHE_DIR"].EndsWith("cache-081") && !pick.Command(false).EnvironmentVariables.ContainsKey("LARP_HAZE_LAB"), "moteur 0.8.1 avec son cache");
                pick.Gtx16 = "on";
                Is(!pick.CanClearAir && !pick.Command(false).EnvironmentVariables.ContainsKey("LARP_LAMP_AIR_FILE"), "un moteur sans ce reglage ne le recoit pas");
                string engine81 = says("vodka-081.exe");
                File.WriteAllText(Path.Combine(app, "vodka-081.exe"), "LLARP_LARP_LAMP_AIR_FILE 081");
                pick.UseEngine();
                Is(pick.CanClearAir && pick.Command(false).EnvironmentVariables["LARP_LAMP_AIR_FILE"] == pick.AirFile && File.ReadAllText(pick.AirFile) == "lamps = off\nlist = 0\n", "fumee enlevee avec le moteur qui sait le faire");
                Is(!pick.Command(false).EnvironmentVariables.ContainsKey("LARP_OVERLAY_STYLE"), "pas de style pour un moteur qui ne le connait pas");
                File.WriteAllText(Path.Combine(app, "vodka-081.exe"), "x LARP_OVERLAY_STYLE LARP_LAMP_AIR_FILE y");
                pick.ShowFps = true;
                Is(pick.CanClearAir && pick.Command(false).EnvironmentVariables["LARP_OVERLAY_STYLE"] == "cryonix" && pick.Command(false).EnvironmentVariables["LARP_PERF_OVERLAY"] == "mini", "compteur Cristal avec le moteur qui le connait");
                Is(pick.Command(false).EnvironmentVariables["LARP_LAZY_PIPELINES"] == "0", "lancement rapide coupe d'abord");
                pick.Quick = true; pick.Save();
                Is(new Engine(app).Quick && pick.Command(false).EnvironmentVariables["LARP_LAZY_PIPELINES"] == "1" && !pick.Command(true).EnvironmentVariables.ContainsKey("LARP_LAZY_PIPELINES"), "lancement rapide pour jouer, jamais pour preparer");
                pick.Quick = false;
                Curves(app);
                pick.ClearAir = false; pick.TellAir(7); pick.Save();
                Is(File.ReadAllText(pick.AirFile) == "lamps = on\nlist = 7\n" && !new Engine(app).ClearAir, "fumee remise, et retenu");
                File.WriteAllText(Path.Combine(app, "vodka-081.exe"), engine81);
                pick.ClearAir = true; pick.UseEngine(); pick.Save();
                string keptFile = Path.Combine(app, "data-avant-081", "7952987A", "settings.ini");
                string before = File.ReadAllText(keptFile);
                File.AppendAllText(pick.SettingsFile, "cle_nouvelle = 1\n");
                pick.UseEngine();
                Is(File.ReadAllText(keptFile) == before, "copie des sauvegardes faite une seule fois");
                pick.Save();
                Is(new Engine(app).Next, "retient le choix");
                pick.Next = false; pick.Lab = false; pick.UseEngine();
                Is(says("vodka.exe") == "nettete!" && pick.Cache.EndsWith("cache"), "revient au moteur habituel et a son cache");

                // ---- 0.9.0 a cote
                string code90 = Path.Combine(root, "kit", "source-090", "crates"), out90 = Path.Combine(root, "kit", "build-090", "x86_64-pc-windows-msvc", "release");
                Directory.CreateDirectory(code90); Directory.CreateDirectory(out90);
                File.WriteAllText(Path.Combine(root, "kit", "source-090", "Cargo.toml"), "");
                File.WriteAllText(Path.Combine(code90, "c.rs"), "");
                File.SetLastWriteTimeUtc(Path.Combine(code90, "c.rs"), DateTime.UtcNow.AddDays(-9));
                File.WriteAllText(Path.Combine(out90, "vodka.exe"), "moteur 090");
                Is(kit.Pending() && kit.Command().WorkingDirectory.EndsWith("source-090") && kit.Command().EnvironmentVariables["CARGO_TARGET_DIR"].EndsWith("build-090"), "propose la 0.9.0, compilee a part");
                Is(kit.Install() == "0.9.0" && !kit.Pending() && says("vodka-090.exe") == "moteur 090" && says("vodka-081.exe") == "moteur 081", "pose la 0.9.0 sans toucher a la 0.8.1");
                pick.Next = true; pick.Trial90 = true;
                Directory.CreateDirectory(Path.Combine(app, "cache-081", "pipelines")); File.WriteAllText(Path.Combine(app, "cache-081", "pipelines", "created.bin"), "prets");
                Directory.CreateDirectory(Path.Combine(app, "cache-081", "dstorage")); File.WriteAllText(Path.Combine(app, "cache-081", "dstorage", "data.bin"), "gros");
                pick.UseEngine();
                Is(Directory.GetFiles(pick.Pack090, "*", SearchOption.AllDirectories).Length == 183 && !Directory.Exists(pick.Pack090 + ".part"), "pose les 183 shaders de remplacement de la 0.9.0");
                Is(pick.In90 && pick.Motor == "0.9.0" && says("vodka.exe") == "moteur 090" && pick.Command(false).EnvironmentVariables["LARP_CACHE_DIR"].EndsWith("cache-090")
                    && pick.Command(true).EnvironmentVariables["LARP_SHADER_REPLACE"].EndsWith("shader-replace-090") && Directory.Exists(Path.Combine(app, "data-avant-090")), "moteur 0.9.0 avec son cache, ses shaders et une copie des sauvegardes");
                Is(File.Exists(Path.Combine(app, "cache-090", "pipelines", "created.bin")) && !Directory.Exists(Path.Combine(app, "cache-090", "dstorage")) && File.Exists(Path.Combine(app, "cache-081", "dstorage", "data.bin")), "reprend les shaders deja prets, sans les textures");
                Is(Ini.Load(pick.SettingsFile).Get("anisotropic_filtering", "") == "on", "routes nettes : filtrage 16x actif");
                pick.Aniso = false; pick.UseEngine(); pick.Save();
                Is(Ini.Load(pick.SettingsFile).Get("anisotropic_filtering", "") == "off" && !new Engine(app).Aniso, "et se coupe");
                pick.Aniso = true;
                pick.Save();
                Is(new Engine(app).Trial90, "retient la 0.9.0");
                Is(!pick.CanLightFg && !pick.Command(false).EnvironmentVariables.ContainsKey("LARP_FG_PICK_FILE"), "MVFG : rien pour un moteur qui ne le connait pas");
                string engine90 = says("vodka-090.exe");
                File.WriteAllText(Path.Combine(app, "vodka-090.exe"), "x LARP_FG_PICK_FILE y");
                pick.LightFg = true; pick.UseEngine(); pick.Save();
                Is(pick.CanLightFg && File.ReadAllText(pick.FgFile) == "generator = mvfg\n" && pick.Command(false).EnvironmentVariables["LARP_FG_PICK_FILE"] == pick.FgFile
                    && !pick.Command(true).EnvironmentVariables.ContainsKey("LARP_FG_PICK_FILE") && new Engine(app).LightFg, "MVFG : choisi, retenu, et dit au moteur");
                pick.LightFg = false; pick.TellFg();
                Is(File.ReadAllText(pick.FgFile) == "generator = fsr\n", "MVFG : retour au FSR");
                pick.KeepWorld = true;
                Is(!pick.Command(false).EnvironmentVariables.ContainsKey("LARP_KEEP_WORLD_BUDGETS"), "monde complet : rien pour un moteur qui ne le connait pas");
                File.WriteAllText(Path.Combine(app, "vodka-090.exe"), "LARP_KEEP_WORLD_BUDGETS et le reste");
                Is(pick.Command(false).EnvironmentVariables["LARP_KEEP_WORLD_BUDGETS"] == "1" && !pick.Command(true).EnvironmentVariables.ContainsKey("LARP_KEEP_WORLD_BUDGETS"), "monde complet : dit au moteur");
                pick.KeepWorld = false;
                pick.Gtx16 = "on"; pick.FrameGen = true; pick.ProfileId = "equilibre";
                File.WriteAllText(Path.Combine(app, "vodka-090.exe"), engine90);
                pick.ApplyProfile();
                Is(!File.ReadAllText(pick.SettingsFile).Contains("console_look") && pick.Command(false).EnvironmentVariables["LARP_DYN_LOD"] == "20,24,0.5,0.85", "rendu console : rien pour un moteur qui ne le connait pas");
                File.WriteAllText(pick.SettingsFile, File.ReadAllText(pick.SettingsFile).Replace("crowd_density = 65%", "crowd_density = 10%"));
                File.WriteAllText(Path.Combine(app, "vodka-090.exe"), "LARP_CONSOLE_LOOK et le reste");
                pick.ApplyProfile();
                string shown = File.ReadAllText(pick.SettingsFile);
                Is(shown.Contains("console_look = 100%") && shown.Contains("frame_rate = 20") && shown.Contains("crowd_density = 10%"), "rendu console : ajoute sans toucher aux choix faits en jeu");
                Is(pick.Command(false).EnvironmentVariables["LARP_DYN_LOD"] == "18,19.5,0.5,0.85", "details regles pour 20 images reelles");
                Is(!pick.Command(false).EnvironmentVariables.ContainsKey("LARP_CLEAN_CARS"), "voitures propres : rien pour un moteur qui ne le connait pas");
                File.WriteAllText(Path.Combine(app, "vodka-090.exe"), "LARP_CONSOLE_LOOK et LARP_CLEAN_CARS");
                Is(pick.Command(false).EnvironmentVariables["LARP_CLEAN_CARS"] == "1" && !pick.Command(true).EnvironmentVariables.ContainsKey("LARP_CLEAN_CARS"), "voitures propres : dit au moteur");
                File.WriteAllText(pick.SettingsFile, shown.Replace("console_look = 100%", "console_look = 50%"));
                pick.ApplyProfile();
                Is(File.ReadAllText(pick.SettingsFile).Contains("console_look = 50%"), "rendu console : garde le dosage choisi en jeu");
                pick.ProfileId = "fluide"; pick.ApplyProfile();
                Is(!File.ReadAllText(pick.SettingsFile).Contains("frame_rate") && File.ReadAllText(pick.SettingsFile).Contains("console_look = 100%"), "pas de limite a 20 sur Fluide");
                pick.ProfileId = "equilibre"; pick.ApplyProfile(); pick.Trial90 = false; pick.ApplyProfile();
                Is(!File.ReadAllText(pick.SettingsFile).Contains("frame_rate"), "la limite a 20 part avec le moteur");
                pick.Trial90 = true;
                File.WriteAllText(Path.Combine(app, "vodka-090.exe"), engine90);
                pick.Trial90 = false; pick.UseEngine();
                Is(says("vodka.exe") == "moteur 081" && pick.Cache.EndsWith("cache-081") && pick.Command(false).EnvironmentVariables["LARP_SHADER_REPLACE"].EndsWith("shader-replace"), "retour a la 0.8.1 en un clic");
                pick.Next = false; pick.UseEngine(); pick.Save();

                string part = Path.Combine(root, "partie"), slots = Path.Combine(part, "data", "7952987A", "saves", "x");
                Func<string, string, DateTime, string> write = delegate(string at, string name, DateTime when)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(at));
                    var b = new byte[400];
                    Encoding.ASCII.GetBytes("ASAV").CopyTo(b, 0);
                    Encoding.Unicode.GetBytes(name).CopyTo(b, 40);
                    File.WriteAllBytes(at, b);
                    File.SetLastWriteTime(at, when);
                    return at;
                };
                var day0 = new DateTime(2026, 12, 13, 19, 0, 0);
                write(Path.Combine(part, "data", "7952987A", "saves-backup-v1-1", "saves", "SARC0000~a", "v7", "0"), "Terre à terre", day0);
                write(Path.Combine(slots, "SARC0015~b", "v641", "0"), "(Auto) Litière cachottière", day0.AddDays(6));
                write(Path.Combine(slots, "Player~c", "v3", "0"), "Player", day0.AddDays(7));
                var mine = new Engine(part);
                var tale = new Story(part);
                tale.Load(mine.Saves);
                Is(tale.All.Count == 2 && tale.All[0].Name == "Terre à terre" && tale.Current == "Litière cachottière", "lit les missions dans les sauvegardes");
                write(Path.Combine(slots, "SARC0015~b", "v642", "0"), "(Auto) Suite", day0.AddDays(7));
                Is(tale.Look(mine.Saves) && !tale.Look(mine.Saves) && tale.Current == "Suite", "note une nouvelle mission une seule fois");
                var told = new Story(part);
                told.Load(mine.Saves);
                Is(told.All.Count == 3 && told.All[2].Name == "Suite", "relit le journal des missions");
                File.WriteAllText(Path.Combine(slots, "SARC0015~b", "v642", "0"), "abc");
                Is(!told.Look(mine.Saves), "ignore une sauvegarde en cours d'ecriture");
                mine.CopySaves();
                string[] copies = Directory.GetDirectories(Path.Combine(part, "copies-sauvegardes"));
                Is(copies.Length == 1 && File.Exists(Path.Combine(copies[0], "x", "Player~c", "v3", "0")), "copie les sauvegardes avant de jouer");
                for (int i = 10; i < 25; i++) Directory.CreateDirectory(Path.Combine(part, "copies-sauvegardes", "2025-01-" + i + "_10-00-00"));
                Directory.CreateDirectory(Path.Combine(part, "copies-sauvegardes", "a-moi"));
                Thread.Sleep(1100);
                mine.CopySaves();
                Is(Directory.GetDirectories(Path.Combine(part, "copies-sauvegardes")).Length == 11 && Directory.Exists(copies[0]) && Directory.Exists(Path.Combine(part, "copies-sauvegardes", "a-moi")), "garde les dix dernieres copies");
                var hours = new History(part);
                var one1 = new Session(); one1.Start = day0; one1.Seconds = 3600; hours.All.Add(one1);
                var two2 = new Session(); two2.Start = day0.AddDays(1); two2.Seconds = 1800; hours.All.Add(two2);
                Is(hours.Played() == 5400 && hours.Played(day0.AddMinutes(10)) == 600 && hours.On(day0) == 3600, "additionne les heures de jeu");

                Is(Presence.IdIn(" 1234567890123456789\r\n") == "1234567890123456789" && Presence.IdIn("mot de passe 1234567890123456789") == "" && Presence.IdIn("123") == "", "n'accepte qu'un numero d'application");
                FakeDiscord();
                var buyer = new Engine(part);
                Is(!buyer.Command(false).EnvironmentVariables.ContainsKey("LARP_OWNED"), "aucun contenu declare par defaut");
                buyer.VicePack = true;
                Is(buyer.Command(false).EnvironmentVariables["LARP_OWNED"] == "9PLVSSH8849X", "declare un seul contenu");
                buyer.Ultimate = true; buyer.Save();
                Is(new Engine(part).Command(false).EnvironmentVariables["LARP_OWNED"] == "9PN4LLBR8RCH,9PLVSSH8849X", "retient les deux contenus");

                string lab = Path.Combine(part, "fumee-test.ini"), shots = Path.Combine(part, "captures", "fumee");
                var seen = new List<string>(); var steps = new List<int>();
                string ranFile = Path.Combine(part, "programmes.ran"); int beat = 0;
                Action<string> engineLike = delegate(string n)
                {
                    seen.Add(Path.GetFileName(n) + "|" + File.ReadAllText(lab));
                    if (n.Contains("vue-")) { File.WriteAllText(ranFile, "liste " + (++beat)); File.SetLastWriteTimeUtc(ranFile, new DateTime(2026, 1, 1).AddSeconds(beat)); }
                };
                var test = new Haze(lab, ranFile, shots, engineLike, delegate(int n) { steps.Add(n); }, 10, 60);
                test.Run();
                int v = Haze.Views;
                Is(seen.Count == v + 2 * Haze.Rounds * Haze.All.Length + 1 && (v == 0 || (seen[0].StartsWith("vue-01") && seen[0].Contains("record = 1"))), "compte ses images");
                Is(seen[v].StartsWith("coupe-01") && !seen[v].Contains("zero") && seen[v + 1].Contains("zero = ") && seen[v + 1].Contains("9c15f00bc28065f6") && seen[v + 3].Contains("d9978c76c746d809") && !seen[v + 3].Contains("9c15f00bc28065f6"), "puis coupe un effet a la fois");
                Is(steps.Contains(Haze.Steps) && steps[steps.Count - 1] == -1 && File.ReadAllText(lab) == Haze.Nothing, "remet l'image normale a la fin");
                bool sane = true;
                foreach (Haze.Try t in Haze.All) foreach (Match m in Regex.Matches(t.Lines, "[0-9a-f]{6,}")) sane &= m.Value.Length == 16;
                Is(sane, "programmes bien ecrits");
                var fails = new Haze(lab, ranFile, shots, delegate(string n) { throw new IOException("x"); }, delegate(int n) { }, 10, 10);
                try { fails.Run(); } catch (IOException) { }
                Is(File.ReadAllText(lab) == Haze.Nothing, "remet l'image normale meme apres une erreur");
                using (var dark = new Bitmap(64, 64)) using (var light = new Bitmap(64, 64))
                {
                    using (Graphics g = Graphics.FromImage(light)) g.Clear(Color.Gray);
                    using (Graphics g = Graphics.FromImage(dark)) g.Clear(Color.Black);
                    Is(Haze.Black(dark) && !Haze.Black(light), "reconnait une image noire");
                }

                var busy = new List<KeyValuePair<string, long>>();
                busy.Add(new KeyValuePair<string, long>("chrome", 900L << 20)); busy.Add(new KeyValuePair<string, long>("Chrome", 700L << 20));
                busy.Add(new KeyValuePair<string, long>("Discord", 400L << 20)); busy.Add(new KeyValuePair<string, long>("spotify", 90L << 20)); busy.Add(new KeyValuePair<string, long>("vodka", 9L << 30));
                string open = Pc.Heavy(busy);
                Is(open.StartsWith("Chrome 1") && open.Contains("Discord") && !open.Contains("Spotify") && !open.Contains("vodka"), "nomme les applis lourdes");
                var wait = new Meter();
                wait.Feed("Cryonix 1.5.0 | GTX | equilibre | gtx16=True moteur=0.8.1");
                int mins;
                string shader = "Z  INFO larp_gpu::host: 30.0 fps, 33.3 ms/frame (x), 1 draws/frame; dropped per frame: 0 without a host pipeline (";
                wait.Feed("2026-12-19T20:10:00.000000" + shader + "5000 being made), 0 indirect");
                wait.Feed("2026-12-19T20:10:05.000000" + shader + "9000 being made), 0 indirect");
                Is(wait.ToMake(out mins) == 9000 && mins == -1, "compte les shaders, sans estimer trop tot");
                for (int i = 1; i <= 60; i++) wait.Feed("2026-12-19T20:" + (10 + (5 + i * 5) / 60).ToString("00") + ":" + ((5 + i * 5) % 60).ToString("00") + ".000000" + shader + (9000 - i * 50) + " being made), 0 indirect");
                Is(wait.ToMake(out mins) == 6000 && mins == 10, "estime le temps restant");
                wait.Feed("2026-12-19T20:20:00.000000" + shader + "0 being made), 0 indirect");
                Is(wait.ToMake(out mins) == 0, "voit la fin des shaders");
                wait.Feed("CRYONIX repere 1 2026-12-19T20:20:00Z a.png");
                Session was = Session.Load("2026-12-19T16:47:49;8115;20.3;16.1;629;842;equilibre;1.3.0"), nowa = Session.Load("2026-12-19T21:07:45;6815;22.8;19.0;157;413;equilibre;1.4.0;0.8.1");
                Is(was.Motor == "0.7.5" && nowa.Motor == "0.8.1" && Session.Load(nowa.Save()).Motor == "0.8.1", "retient le moteur de chaque session");
                string verdict = nowa.Against(was);
                Is(verdict.StartsWith("70") && verdict.Contains("2 FPS") && verdict.Contains("0.7.5"), "compare deux sessions");
                Is(nowa.Against(null) == "" && was.Against(nowa).Length > 0, "ne compare que ce qui est comparable");

                string old = Path.Combine(root, "vodka-data"), other = Path.Combine(root, "autre");
                Directory.CreateDirectory(Path.Combine(old, "7952987A", "saves"));
                File.WriteAllText(Path.Combine(old, "7952987A", "saves", "a.sav"), "partie");
                Directory.CreateDirectory(other);
                var fresh = new Engine(other);
                Is(fresh.ImportVodka(old) && File.ReadAllText(Path.Combine(fresh.Saves, "a.sav")) == "partie", "reprend les sauvegardes de Vodka");
                Is(File.Exists(Path.Combine(old, "7952987A", "saves", "a.sav")) && !fresh.ImportVodka(old), "une seule fois, sans toucher aux originales");
                Is(again.Command(true).Arguments.StartsWith("prepare-shaders "), "commande de preparation");

                // Choisir ou importer une sauvegarde.
                string house = Path.Combine(root, "choix"), away = Path.Combine(root, "vodka-roaming", "data");
                Directory.CreateDirectory(house);
                var heir = new Engine(house);
                Func<string, string> deep = delegate(string top) { return Path.Combine(top, "0009000000000001", "00000000-0000-0000-0000-00007952987a"); };
                Action<string, string, int, string, DateTime> keep1 = delegate(string top, string slot, int n, string name, DateTime when)
                {
                    write(Path.Combine(deep(top), slot, "v" + n, "0"), name, when);
                    File.WriteAllText(Path.Combine(deep(top), slot, "v" + n, "manifest"), "m");
                };
                string theirs = Path.Combine(away, "7952987A", "saves");
                Is(Vaults.All(heir, away, new List<string>()).Count == 0 && Vaults.Find(away).Length == 0, "aucune sauvegarde : rien a choisir");
                keep1(heir.Saves, "SARC0015~a", 3, "(Auto) Depart", day0);
                keep1(heir.Saves, "SettingsProfileSettings~s", 2, "Reglages", day0);
                keep1(heir.Saves, "SARC0002~z", 1, "Vieille", day0.AddDays(-3));
                keep1(theirs, "SARC0015~a", 40, "(Auto) Loin", day0.AddDays(5));
                keep1(theirs, "SARC0000~b", 12, "Milieu", day0.AddDays(4));
                Directory.CreateDirectory(Path.Combine(deep(theirs), "SARC0015~a", "v41"));
                List<Vault> choice = Vaults.All(heir, away, new List<string>());
                Is(choice.Count == 2 && choice[0].Kind == From.Now && choice[0].Name == "Depart" && choice[1].Kind == From.Vodka && choice[1].Name == "Loin" && choice[1].Slots == 2, "trouve la sauvegarde de Vodka, sans la version inachevee");
                bool every = true;
                foreach (string d in new[] { theirs, away, Path.GetDirectoryName(away), Path.GetDirectoryName(theirs), deep(theirs), Path.Combine(deep(theirs), "SARC0000~b"), Path.Combine(theirs, "0009000000000001") }) every &= Vaults.Find(d) == theirs;
                Is(every && Vaults.Find(root).Length == 0, "retrouve les sauvegardes depuis n'importe quel dossier autour");
                Is(Vaults.Use(heir, theirs).Length == 0 && Vaults.Read(heir.Saves, From.Now).Name == "Loin" && Vaults.Read(heir.Saves, From.Now).Slots == 2, "met la sauvegarde choisie en place");
                Is(File.Exists(Path.Combine(deep(heir.Saves), "SettingsProfileSettings~s", "v2", "0")) && Vaults.Read(theirs, From.Vodka).Slots == 2, "garde les reglages du jeu et ne touche pas a l'originale");
                choice = Vaults.All(heir, away, new List<string>());
                Is(choice.Count == 2 && choice[1].Kind == From.Kept && choice[1].Name == "Depart" && choice[1].Slots == 2, "l'ancienne reste dans la liste, sans doublon de Vodka");
                Is(Vaults.Use(heir, choice[1].Path).Length == 0 && Vaults.Read(heir.Saves, From.Now).Name == "Depart" && Directory.GetDirectories(Vaults.Kept(heir)).Length == 2, "revient en arriere");
                string alien = Path.Combine(root, "etranger");
                write(Path.Combine(alien, "0009000000000999", "t", "SARC0000~b", "v1", "0"), "Autre", day0);
                File.WriteAllText(Path.Combine(alien, "0009000000000999", "t", "SARC0000~b", "v1", "manifest"), "m");
                Is(Vaults.Use(heir, alien).Length > 0 && Vaults.Use(heir, heir.Saves).Length > 0 && Vaults.Use(heir, other).Length > 0 && Vaults.Read(heir.Saves, From.Now).Name == "Depart" && !Directory.Exists(heir.Saves + ".import"), "refuse un autre profil, son propre dossier et un dossier vide");
            }
            finally { Directory.Delete(root, true); }
            Console.WriteLine(failed == 0 ? "TOUT EST BON" : failed + " ECHEC(S)");
            return failed;
        }
    }
}
