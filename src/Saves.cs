// Cryonix : choisir une sauvegarde ou en importer une.
// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Cryonix
{
    enum From { Now, Vodka, VodkaCopy, Copy, Kept, Folder }

    /// Un jeu complet de sauvegardes, quelque part sur le disque.
    sealed class Vault
    {
        public string Path, Name = "", Mark = "";
        public From Kind;
        public DateTime At;
        public int Slots;
    }

    /// Lit, compare et met en place des sauvegardes. La source n'est jamais modifiee, et rien n'est efface :
    /// celle qu'on remplace part dans "sauvegardes-remplacees".
    static class Vaults
    {
        // Le profil que Vodka presente au jeu : un dossier d'un autre nom serait ignore.
        const string Player = "0009000000000001";
        const string Title = "7952987A";
        public static string Kept(Engine e) { return Path.Combine(e.Root, "sauvegardes-remplacees"); }

        static bool Story(string slot) { return Path.GetFileName(slot).StartsWith("SARC", StringComparison.OrdinalIgnoreCase); }

        /// Les emplacements d'un dossier "saves" : profil, titre, puis un dossier par emplacement.
        static List<string> SlotsOf(string saves)
        {
            var all = new List<string>();
            foreach (string who in Directory.GetDirectories(saves))
                foreach (string title in Directory.GetDirectories(who)) all.AddRange(Directory.GetDirectories(title));
            return all;
        }
        static bool Holds(string saves)
        {
            try { return Directory.Exists(saves) && SlotsOf(saves).Exists(Story); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// Le dossier "saves" designe par celui que la personne a choisi, un peu plus haut ou un peu plus bas. Vide sinon.
        public static string Find(string chosen)
        {
            if (string.IsNullOrEmpty(chosen) || !Directory.Exists(chosen)) return "";
            foreach (string below in new[] { "", "saves", Path.Combine(Title, "saves"), Path.Combine("data", Title, "saves") })
                if (Holds(Path.Combine(chosen, below))) return Path.Combine(chosen, below);
            string up = chosen.TrimEnd('\\', '/');
            for (int i = 0; i < 4; i++)
            {
                up = Path.GetDirectoryName(up);
                if (string.IsNullOrEmpty(up)) return "";
                if (Holds(up)) return up;
            }
            return "";
        }

        /// La derniere version complete d'un emplacement : son numero, ou -1 si aucune ne se lit. 0 pour l'ancien format, sans versions.
        static int Last(string slot, out string folder)
        {
            int best = -1; bool any = false;
            folder = slot;
            foreach (string v in Directory.GetDirectories(slot, "v*"))
            {
                int n;
                if (!int.TryParse(Path.GetFileName(v).Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out n)) continue;
                any = true;
                var manifest = new FileInfo(Path.Combine(v, "manifest")); var data = new FileInfo(Path.Combine(v, "0"));
                if (n > best && manifest.Exists && manifest.Length > 0 && data.Exists && data.Length > 0) { best = n; folder = v; }
            }
            return any ? best : Directory.GetFiles(slot).Length > 0 ? 0 : -1;
        }

        /// Ce que contient ce dossier. Null s'il n'y a pas de partie dedans.
        public static Vault Read(string saves, From kind)
        {
            if (!Holds(saves)) return null;
            var v = new Vault();
            v.Path = saves; v.Kind = kind;
            var marks = new List<string>();
            foreach (string slot in SlotsOf(saves))
            {
                if (!Story(slot)) continue;
                string at; int n = Last(slot, out at);
                if (n < 0) continue;
                v.Slots++;
                string save = Path.Combine(at, "0");
                DateTime when = File.Exists(save) ? File.GetLastWriteTime(save) : Directory.GetLastWriteTime(slot);
                // A deux secondes pres : une cle USB arrondit les heures.
                marks.Add(Path.GetFileName(slot).ToUpperInvariant() + n + "@" + when.ToUniversalTime().Ticks / 40000000);
                if (when <= v.At) continue;
                v.At = when;
                v.Name = "";
                try { if (File.Exists(save)) v.Name = Cryonix.Story.TitleOf(save); } catch (IOException) { }
            }
            if (v.Slots == 0) return null;
            marks.Sort(StringComparer.Ordinal);
            v.Mark = string.Join("|", marks.ToArray());
            return v;
        }

        /// Tout ce qu'on peut choisir : celle du jeu en premier, puis les autres, de la plus recente a la plus ancienne, sans doublon.
        public static List<Vault> All(Engine e, string vodkaData, List<string> picked)
        {
            var all = new List<Vault>();
            var known = new HashSet<string>();
            Vault now = Safe(e.Saves, From.Now);
            if (now != null) known.Add(now.Mark);
            Action<string, From> add = delegate(string path, From kind)
            {
                Vault v = Safe(path, kind);
                if (v != null && known.Add(v.Mark)) all.Add(v);
            };
            foreach (string p in picked) add(p, From.Folder);
            add(Path.Combine(vodkaData, Title, "saves"), From.Vodka);
            foreach (string d in Under(Kept(e), "*")) add(d, From.Kept);
            foreach (string d in Under(e.Copies, "*")) if (!d.EndsWith(".part", StringComparison.Ordinal)) add(d, From.Copy);
            foreach (string home in new[] { Path.Combine(vodkaData, Title), Path.GetDirectoryName(e.Saves) })
                foreach (string d in Under(home, "saves-backup*")) add(Find(d), From.VodkaCopy);
            all.Sort(delegate(Vault a, Vault b) { return b.At.CompareTo(a.At); });
            if (now != null) all.Insert(0, now);
            return all;
        }
        static Vault Safe(string path, From kind)
        {
            try { return path.Length == 0 ? null : Read(path, kind); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        static string[] Under(string folder, string like) { try { return Directory.Exists(folder) ? Directory.GetDirectories(folder, like) : new string[0]; } catch (IOException) { return new string[0]; } catch (UnauthorizedAccessException) { return new string[0]; } }

        /// Met cette sauvegarde a la place de celle du jeu. Rend "" si tout va bien, sinon la raison ; dans ce cas rien n'a change.
        public static string Use(Engine e, string source)
        {
            string saves = e.Saves, title = Path.GetDirectoryName(saves), staged = Path.Combine(title, "saves.import");
            string full = Path.GetFullPath(source).TrimEnd('\\', '/') + Path.DirectorySeparatorChar, mine = Path.GetFullPath(saves) + Path.DirectorySeparatorChar;
            if (full.StartsWith(mine, StringComparison.OrdinalIgnoreCase) || mine.StartsWith(full, StringComparison.OrdinalIgnoreCase))
                return T.S("c'est déjà le dossier du jeu.", "this already is the game's folder.");
            try
            {
                Vault want = Read(source, From.Folder);
                if (want == null) return T.S("aucune partie dans ce dossier.", "no game saves in this folder.");
                if (!Directory.Exists(Path.Combine(source, Player))) return T.S("elle vient d'un autre profil, le jeu ne la verrait pas.", "it belongs to another profile, the game would not see it.");
                Directory.CreateDirectory(title);
                if (Directory.Exists(staged)) Directory.Delete(staged, true);
                Engine.CopyTree(source, staged);
                Vault got = Read(staged, From.Folder);
                // La copie doit etre identique : une sauvegarde en cours d'ecriture ou un disque plein s'arretent ici.
                if (got == null || got.Slots != want.Slots || got.Name != want.Name || Weight(staged) != Weight(source)) { Directory.Delete(staged, true); return T.S("la copie est incomplète.", "the copy is incomplete."); }
                // Les reglages du jeu ne sont pas toujours dans la source : ceux d'ici restent alors.
                if (Directory.Exists(saves))
                {
                    var there = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string slot in SlotsOf(staged)) there.Add(slot.Substring(staged.Length));
                    foreach (string slot in SlotsOf(saves))
                        if (!Story(slot) && !there.Contains(slot.Substring(saves.Length))) Engine.CopyTree(slot, staged + slot.Substring(saves.Length));
                }
                string kept = "";
                if (Directory.Exists(saves))
                {
                    string stamp = Path.Combine(Kept(e), DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
                    kept = stamp;
                    for (int i = 2; Directory.Exists(kept); i++) kept = stamp + "-" + i;
                    Directory.CreateDirectory(Kept(e));
                    Directory.Move(saves, kept);
                }
                try { Directory.Move(staged, saves); }
                catch (Exception) { if (kept.Length > 0 && !Directory.Exists(saves)) Directory.Move(kept, saves); throw; }
                return "";
            }
            catch (IOException x) { return x.Message; }
            catch (UnauthorizedAccessException x) { return x.Message; }
        }

        static long Weight(string folder)
        {
            long all = 0;
            foreach (string f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) all += 1 + new FileInfo(f).Length;
            return all;
        }
    }

    sealed partial class MainForm
    {
        // ---- page Sauvegardes

        List<Vault> vaults;
        readonly List<string> picked = new List<string>();
        Vault asked;
        bool sorting, swapping;
        int firstVault;
        string swapped = "";

        void Gather()
        {
            if (sorting) return;
            sorting = true;
            string[] mine = picked.ToArray();
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<Vault> found = null;
                try { found = Vaults.All(engine, Engine.VodkaData, new List<string>(mine)); } catch (Exception x) { Oops(x); }
                Later(delegate { sorting = false; if (found != null) vaults = found; Invalidate(); });
            });
        }

        static string Origin(From k)
        {
            return k == From.Vodka ? "Vodka" : k == From.VodkaCopy ? T.S("Copie faite par Vodka", "Copy made by Vodka") : k == From.Copy ? T.S("Copie d'avant une partie", "Copy from before a game")
                : k == From.Kept ? T.S("Remplacée ici", "Replaced here") : k == From.Folder ? T.S("Dossier choisi", "Chosen folder") : "Cryonix";
        }
        static string Titled(Vault v) { return v.Name.Length > 0 ? v.Name : T.S("Partie sans nom", "Unnamed save"); }
        static string Slotted(Vault v) { return v.Slots + (v.Slots == 1 ? T.S(" emplacement", " slot") : T.S(" emplacements", " slots")); }

        void SavesPage(Graphics g)
        {
            Vault now = vaults != null && vaults.Count > 0 && vaults[0].Kind == From.Now ? vaults[0] : null;
            Write(g, T.S("Le jeu utilise", "The game uses"), 16, false, Ink.Muted, In, 112);
            if (vaults == null) return;
            Title(g, now == null ? T.S("Aucune partie", "No save yet") : Cut(g, Titled(now), Ink.Title(48), 640), 48, Ink.Text, In - 2, 132);
            Write(g, now == null ? T.S("Choisis-en une, ou lance le jeu pour commencer.", "Choose one, or start the game to begin.") : T.S("Sauvegardée ", "Saved ") + When(now.At) + ", " + Slotted(now), 16, false, Ink.Muted, In, 190);
            float w = 206;
            Slope(g, "import", T.S("Importer un dossier", "Import a folder"), new RectangleF(Out - w, 140, w, 42), true, ImportFolder);
            Small(g, "where", T.S("Ouvrir le dossier", "Open the folder"), new RectangleF(Out - w - 166, 142, 150, 38), delegate { Open(engine.Saves); });

            float y = 236;
            if (asked != null && !Busy) { Ask(g, now, y); return; }
            if (swapped.Length > 0) { Write(g, Cut(g, swapped, Ink.Font(16, true), Out - In), 16, true, Ink.Ice, In, y); y += 34; }
            else if (Busy) { Write(g, T.S("Ferme le jeu pour changer de sauvegarde.", "Close the game to change saves."), 16, true, Ink.Ember, In, y); y += 34; }
            else if (notice != null) { Write(g, Cut(g, notice, Ink.Font(16, true), Out - In), 16, true, Ink.Ember, In, y); y += 34; }
            int skip = now == null ? 0 : 1, count = vaults.Count - skip, room = (int)((660 - y) / 60);
            firstVault = Math.Max(0, Math.Min(firstVault, count - room));
            Line(g, In, y, Out, 28);
            if (count == 0) { Write(g, T.S("Aucune autre sauvegarde trouvée. Cryonix cherche celles de Vodka et ses propres copies.", "No other save found. Cryonix looks for Vodka's and its own copies."), 16, false, Ink.Muted, In, y + 20); return; }
            for (int i = 0; i < room && firstVault + i < count; i++, y += 60)
            {
                Vault v = vaults[skip + firstVault + i];
                string id = "v:" + i;
                float over = Over(id);
                var row = new RectangleF(In - 14, y + 1, Out - In + 28, 58);
                if (over > 0) using (var b = new SolidBrush(Ink.Edge((int)(16 * over)))) g.FillRectangle(b, row);
                Write(g, Cut(g, Titled(v), Ink.Font(18, true), 440), 18, true, Ink.Text, In, y + 9);
                Write(g, Origin(v.Kind) + ", " + Slotted(v), 15, false, Ink.Muted, In, y + 33);
                Write(g, char.ToUpper(When(v.At)[0], CultureInfo.CurrentCulture) + When(v.At).Substring(1), 16, false, Ink.Text, In + 480, y + 20);
                if (now != null && v.At < now.At.AddSeconds(-2)) Write(g, T.S("plus ancienne", "older"), 15, false, Ink.Faint, In + 710, y + 21);
                else if (now != null) Write(g, T.S("plus récente", "newer"), 15, true, Ink.Ice, In + 710, y + 21);
                if (Busy) { Line(g, In, y + 60, Out, 28); continue; }
                RightOf(g, T.S("Utiliser", "Use"), 16, true, Mix(Ink.Ice, Ink.Text, over), Out, y + 20);
                Ring(g, id, row);
                Put(id, row, delegate { asked = v; swapped = ""; notice = null; Sound.Play("page"); });
                Line(g, In, y + 60, Out, 28);
            }
            if (count > room)
            {
                Write(g, (firstVault + 1) + T.S(" à ", " to ") + Math.Min(count, firstVault + room) + T.S(" sur ", " of ") + count, 15, false, Ink.Muted, In, 676);
                Small(g, "up", "‹", new RectangleF(Out - 92, 666, 40, 34), delegate { firstVault -= room; });
                Small(g, "down", "›", new RectangleF(Out - 40, 666, 40, 34), delegate { firstVault += room; });
            }
        }

        void Ask(Graphics g, Vault now, float y)
        {
            Vault v = asked;
            Line(g, In, y, Out, 28);
            Write(g, T.S("Reprendre cette partie ?", "Continue from this save?"), 16, false, Ink.Muted, In, y + 26);
            Title(g, Cut(g, Titled(v), Ink.Title(40), Out - In), 40, Ink.Text, In - 1, y + 48);
            Write(g, Origin(v.Kind) + ", " + When(v.At) + ", " + Slotted(v), 16, false, Ink.Muted, In, y + 98);
            float at = y + 140;
            if (now != null && v.At < now.At.AddSeconds(-2))
            {
                Write(g, T.S("Elle est plus ancienne que la tienne : ce que tu as fait depuis n'y est pas.", "It is older than yours: what you did since is not in it."), 17, true, Ink.Ember, In, at);
                at += 28;
            }
            Write(g, now == null ? T.S("L'originale reste où elle est, Cryonix en prend une copie.", "The original stays where it is, Cryonix takes a copy.")
                : T.S("La tienne n'est pas effacée : elle reste dans cette liste. L'originale reste aussi où elle est.", "Yours is not erased: it stays in this list. The original also stays where it is."), 16, false, Ink.Text, In, at);
            at += 26;
            Write(g, Cut(g, v.Path, Ink.Font(14, false), Out - In), 14, false, Ink.Faint, In, at);
            at += 40;
            Slope(g, "yes", swapping ? T.S("Copie…", "Copying…") : T.S("Utiliser celle-ci", "Use this one"), new RectangleF(In + 4, at, 180, 44), true, Swap);
            if (!swapping) Small(g, "no", T.S("Annuler", "Cancel"), new RectangleF(In + 204, at + 3, 104, 38), delegate { asked = null; });
            if (notice != null) Write(g, Cut(g, notice, Ink.Font(16, true), Out - In), 16, true, Ink.Ember, In, at + 64);
        }

        void Swap()
        {
            notice = null;
            if (swapping || Busy || asked == null) return;
            if (EngineRuns()) { notice = T.S("Ferme le jeu et Vodka d'abord.", "Close the game and Vodka first."); Sound.Play("souci"); return; }
            swapping = true;
            Vault want = asked;
            var known = new List<string>(picked);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string why;
                try { why = Vaults.Use(engine, want.Path); } catch (Exception x) { why = x.Message; }
                if (why.Length == 0) try { lock (story) { story.Current = ""; story.Look(engine.Saves); } } catch (Exception x) { Oops(x); }
                // La liste est relue avant d'annoncer que c'est fait : la page ne montre jamais l'ancienne.
                List<Vault> found = null;
                try { found = Vaults.All(engine, Engine.VodkaData, known); } catch (Exception x) { Oops(x); }
                Later(delegate
                {
                    swapping = false;
                    if (found != null) vaults = found;
                    Sound.Play(why.Length == 0 ? "pret" : "souci");
                    if (why.Length > 0) notice = T.S("Rien n'a changé : ", "Nothing changed: ") + why;
                    else { asked = null; firstVault = 0; swapped = T.S("C'est fait. Le jeu reprendra à « ", "Done. The game will continue at “") + Titled(want) + T.S(" ».", "”."); }
                    Invalidate();
                });
            });
        }

        void ImportFolder()
        {
            if (Busy || swapping) return;
            notice = null; swapped = "";
            using (var d = new FolderBrowserDialog())
            {
                d.Description = T.S("Dossier des sauvegardes. Pour Vodka : app.skuza.vodka", "Saves folder. For Vodka: app.skuza.vodka");
                d.ShowNewFolderButton = false;
                if (Directory.Exists(Engine.VodkaData)) d.SelectedPath = Engine.VodkaData;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Chosen(d.SelectedPath);
            }
        }

        void Chosen(string folder)
        {
            string saves = Vaults.Find(folder);
            Vault v = null;
            try { if (saves.Length > 0) v = Vaults.Read(saves, From.Folder); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            asked = null;
            if (v == null) { notice = T.S("Pas de sauvegarde du jeu dans ce dossier.", "No game saves in this folder."); return; }
            if (!picked.Contains(saves)) picked.Add(saves);
            asked = v;
            Gather();
        }
    }
}
