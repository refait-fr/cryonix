// Le bouton Mesurer : le meme trajet rapide, refait par VIrage (github.com/VIrage-bench/VIrage, GPL-3.0-or-later),
// une fois pour chauffer puis deux fois avec chaque moteur, dans l'ordre ancien, nouveau, nouveau, ancien.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Cryonix
{
    sealed class Bench
    {
        /// La version que l'equipe de Vodka a relue pour la 0.9.0. L'empreinte est celle de sa page GitHub.
        const string Name = "virage-v0.7.3-win-x64";
        const string Url = "https://github.com/VIrage-bench/VIrage/releases/download/v0.7.3/" + Name + ".zip";
        const string Sha = "157326c0b9a89ea5d6f0e2a7c1322a75779559e3c521ba218e2f1e714ef6be3d";

        readonly Engine engine;
        readonly string home, stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        readonly List<string> plan = new List<string>();
        readonly Dictionary<string, List<double>> found = new Dictionary<string, List<double>>();
        int step, again;
        public string Problem = "";
        public int Step { get { return step + 1; } }
        public int Steps { get { return plan.Count; } }
        public bool More { get { return Problem.Length == 0 && step < plan.Count; } }

        public Bench(Engine engine)
        {
            this.engine = engine;
            home = Path.Combine(engine.Root, "mesure");
            string now = engine.Exe090, before = Before(engine.Root);
            plan.Add(now);
            if (before == null) { plan.Add(now); plan.Add(now); }
            else plan.AddRange(new[] { before, now, now, before });
        }

        /// Le moteur mis de cote en dernier, s'il y en a un.
        public static string Before(string root)
        {
            string last = null;
            foreach (string f in Directory.GetFiles(root, "vodka-090-avant-*.exe"))
                if (last == null || File.GetLastWriteTimeUtc(f) > File.GetLastWriteTimeUtc(last)) last = f;
            return last;
        }

        static string Mods(string root) { return Path.Combine(root, "mods"); }

        /// Le moteur charge tout ce qui est dans mods : un reste d'une mesure coupee n'y va jamais en partie.
        public static void Clean(string root)
        {
            if (!Directory.Exists(Mods(root))) return;
            foreach (string f in Directory.GetFiles(Mods(root), "virage*.dll")) File.Delete(f);
        }

        /// Hors de la fenetre : 7 Mo a telecharger la premiere fois.
        public void Prepare()
        {
            string tool = Path.Combine(home, Name);
            if (!File.Exists(Path.Combine(tool, "virage.exe")))
            {
                Directory.CreateDirectory(home);
                string zip = Path.Combine(home, Name + ".zip"), part = tool + ".part";
                using (var net = new WebClient()) net.DownloadFile(Url, zip);
                if (Updater.Sha(zip) != Sha) { File.Delete(zip); throw new InvalidDataException(T.S("le fichier de VIrage n'est pas celui attendu", "the VIrage file is not the expected one")); }
                if (Directory.Exists(part)) Directory.Delete(part, true);
                ZipFile.ExtractToDirectory(zip, part);
                Directory.Move(Path.Combine(part, Name), tool);
                Directory.Delete(part, true);
            }
            // Les reglages du joueur, dans un dossier a part : ses sauvegardes et ses reglages ne servent que de modele.
            string from = Path.GetDirectoryName(engine.SettingsFile), to = Path.Combine(home, "reglages", Path.GetFileName(from));
            Directory.CreateDirectory(to);
            File.Copy(engine.SettingsFile, Path.Combine(to, "settings.ini"), true);
            string storage = Path.Combine(from, "storage", "settings");
            if (Directory.Exists(storage)) Engine.CopyTree(storage, Path.Combine(to, "storage", "settings"));
            Ini ini = Ini.Load(Path.Combine(to, "settings.ini"));
            ini.Set("picture", "frame_generation", "off");
            ini.Save(Path.Combine(to, "settings.ini"));
            Directory.CreateDirectory(Mods(engine.Root));
        }

        string Runs { get { return Path.Combine(home, "resultats", stamp, Step + "-" + Path.GetFileNameWithoutExtension(plan[step])); } }

        public ProcessStartInfo Command()
        {
            Clean(engine.Root);
            Directory.CreateDirectory(Runs);
            ProcessStartInfo info = engine.Command(false);
            string port = Regex.Match(info.Arguments, @"--execute (.*?) -- ").Groups[1].Value;
            var args = new StringBuilder("--track ").Append(Engine.Quote(Path.Combine(home, Name, "tracks", "zones", "fast-drive.toml")));
            args.Append(" --executable ").Append(Engine.Quote(plan[step]));
            args.Append(" --game ").Append(Engine.Quote(Path.Combine(engine.GameDir, Engine.GameExe)));
            args.Append(" --title-settings ").Append(Engine.Quote(Path.Combine(home, "reglages", Path.GetFileName(Path.GetDirectoryName(engine.SettingsFile)))));
            args.Append(" --runs ").Append(Engine.Quote(Runs));
            args.Append(" --cache ").Append(Engine.Quote(engine.Cache));
            args.Append(" --mods-dir ").Append(Engine.Quote(Mods(engine.Root)));
            args.Append(" --env-prefix LARP_ --startup-timeout 1800 --idle-timeout 120");
            foreach (string a in port.Split(' ')) args.Append(" --arg=").Append(a);
            info.FileName = Path.Combine(home, Name, "virage.exe");
            info.Arguments = args.ToString();
            info.WorkingDirectory = Path.Combine(home, Name);
            // Sans limite, sans images ajoutees et avec un decor fixe : sinon on mesurerait nos reglages, pas le moteur.
            info.EnvironmentVariables["LARP_FRAME_RATE"] = "1000";
            info.EnvironmentVariables["LARP_FRAME_PACING"] = "off";
            info.EnvironmentVariables.Remove("LARP_DYN_LOD");
            return info;
        }

        /// Lit le compte rendu de l'essai qui finit, puis passe au suivant.
        public void Done(int code)
        {
            Clean(engine.Root);
            // Le dossier de chaque essai porte son heure : le dernier est celui qui finit.
            string[] all = Directory.GetFiles(Runs, "run.json", SearchOption.AllDirectories);
            Array.Sort(all, StringComparer.Ordinal);
            string report = all.Length > 0 ? File.ReadAllText(all[all.Length - 1]) : "";
            // La camera de VIrage quitte parfois la route : le trajet se refait, deux fois en tout.
            if (code != 0 && report.Contains("camera_not_on_route") && again++ < 2) return;
            double fps = Fps(report);
            // 3 : trajet fini, mais d'autres programmes ont trop travaille. Garde, et dit a la fin.
            if ((code != 0 && code != 3) || fps <= 0)
            {
                string why = Regex.Match(report, "\"reason\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"").Groups[1].Value;
                Problem = code == 16 ? T.S("d'autres programmes travaillent trop, ferme-les", "other programs are too busy, close them")
                    : why.Length > 0 ? why : T.S("VIrage s'est arrêté, code ", "VIrage stopped, code ") + code;
                return;
            }
            if (code == 3) Disturbed = true;
            if (step > 0)
            {
                if (!found.ContainsKey(plan[step])) found[plan[step]] = new List<double>();
                found[plan[step]].Add(fps);
            }
            step++;
        }

        public bool Disturbed;

        public static double Fps(string report)
        {
            double v;
            Match m = Regex.Match(report, "\"fps_mean_of_passes\"\\s*:\\s*([\\d.]+)");
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        static string Mean(List<double> all)
        {
            double sum = 0;
            foreach (double v in all) sum += v;
            return (sum / all.Count).ToString("0.0", CultureInfo.CurrentCulture) + " FPS";
        }

        public string Says()
        {
            string s = T.S("Mesure finie. Moteur actuel : ", "Benchmark done. Current engine: ") + Mean(found[plan[0]]);
            foreach (string exe in found.Keys) if (exe != plan[0]) s += T.S(", celui d'avant : ", ", previous one: ") + Mean(found[exe]);
            return s + (Disturbed ? T.S(". D'autres programmes ont gêné.", ". Other programs interfered.") : ".");
        }
    }
}
