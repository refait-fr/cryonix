// Cryonix : l'interface. Tout est dessine ici, sur une scene de glace calculee en 3D.
// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Cryonix
{
    static class Ink
    {
        public static readonly Color Back = Color.FromArgb(6, 14, 22);
        public static readonly Color Text = Color.FromArgb(240, 247, 251);
        public static readonly Color Muted = Color.FromArgb(158, 182, 196);
        public static readonly Color Faint = Color.FromArgb(110, 136, 152);
        public static readonly Color Ice = Color.FromArgb(159, 227, 245);
        /// La lumiere prise dans la glace : ce qui est allume, ce qui demande l'attention.
        public static readonly Color Ember = Color.FromArgb(255, 188, 116);
        public static readonly Color Deep = Color.FromArgb(4, 22, 34);
        public static Color Night(int a) { return Color.FromArgb(a, 6, 14, 22); }
        public static Color Edge(int a) { return Color.FromArgb(a, 190, 232, 246); }

        // Les polices sont dans l'exe. Si Windows les refuse, Segoe UI prend la place.
        static readonly PrivateFontCollection own = new PrivateFontCollection();
        static readonly List<IntPtr> held = new List<IntPtr>();
        static FontFamily title, text;
        static readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();
        static void Open()
        {
            if (text != null) return;
            try
            {
                foreach (string name in new[] { "titre.ttf", "texte.ttf", "texte-gras.ttf" })
                {
                    byte[] b = Bytes(name);
                    IntPtr p = Marshal.AllocCoTaskMem(b.Length);
                    Marshal.Copy(b, 0, p, b.Length);
                    own.AddMemoryFont(p, b.Length);
                    held.Add(p);
                }
                foreach (FontFamily f in own.Families) if (f.Name == "Cryonix Titre") title = f; else if (f.Name == "Cryonix Texte") text = f;
            }
            catch (Exception) { }
            // Des lettres toutes de la meme largeur sont des carres vides : la police n'a pas pris.
            if (text != null && !Drawn(text)) text = null;
            if (title != null && !Drawn(title)) title = null;
            if (text == null) text = Named("Cryonix Texte", "Segoe UI");
            if (title == null) title = Named("Cryonix Titre", "Bahnschrift SemiBold Condensed", "Bahnschrift", "Segoe UI");
        }
        static bool Drawn(FontFamily f)
        {
            try
            {
                using (var b = new Bitmap(8, 8)) using (Graphics g = Graphics.FromImage(b)) using (var font = new Font(f, 40, GraphicsUnit.Pixel))
                    return g.MeasureString("iiiiii", font).Width < g.MeasureString("MMMMMM", font).Width * .8f;
            }
            catch (Exception) { return false; }
        }
        static FontFamily Named(params string[] names)
        {
            foreach (string n in names) using (var probe = new Font(n, 10f)) if (probe.Name == n) return new FontFamily(n);
            return FontFamily.GenericSansSerif;
        }
        public static byte[] Bytes(string name)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                var b = new byte[s.Length];
                for (int at = 0, n; at < b.Length; at += n) if ((n = s.Read(b, at, b.Length - at)) == 0) break;
                return b;
            }
        }
        public static Font Font(float px, bool bold) { return Get(px, bold ? 1 : 0); }
        public static Font Title(float px) { return Get(px, 2); }
        static Font Get(float px, int kind)
        {
            Open();
            int key = (int)(px * 10) * 4 + kind;
            Font f;
            if (fonts.TryGetValue(key, out f)) return f;
            FontFamily from = kind == 2 ? title : text;
            FontStyle style = kind == 1 ? FontStyle.Bold : FontStyle.Regular;
            if (!from.IsStyleAvailable(style)) style = style == FontStyle.Bold ? FontStyle.Regular : FontStyle.Bold;
            return fonts[key] = new Font(from, px, style, GraphicsUnit.Pixel);
        }

        public static GraphicsPath Round(RectangleF r, float d)
        {
            var p = new GraphicsPath();
            d = Math.Min(d, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// Une plaque de glace taillee : le coin du haut a droite est casse.
        public static GraphicsPath Slab(RectangleF r, float c)
        {
            var p = new GraphicsPath();
            p.AddPolygon(new[] { new PointF(r.X, r.Y), new PointF(r.Right - c, r.Y), new PointF(r.Right, r.Y + c), new PointF(r.Right, r.Bottom), new PointF(r.X, r.Bottom) });
            return p;
        }

        /// Une plaque penchee, aux coins adoucis : ou on est, ce qui est choisi, et Jouer.
        public static GraphicsPath Slope(RectangleF r)
        {
            GraphicsPath p = Round(r, 9);
            // Penchee autour de son milieu, comme celles de Vodka.
            using (var m = new Matrix(1, 0, -.21f, 1, .21f * (r.Y + r.Height / 2), 0)) p.Transform(m);
            return p;
        }

        /// Un cristal debout : le repere de tout ce qui est choisi.
        public static PointF[] Shard(float x, float y, float w, float h)
        {
            return new[] { new PointF(x, y + h * .30f), new PointF(x + w * .62f, y), new PointF(x + w, y + h * .22f), new PointF(x + w, y + h), new PointF(x, y + h) };
        }
    }

    /// Des sons de glace, calcules pour Cryonix. Aucun ne doit gener : volume bas, et silence pendant le jeu.
    static class Sound
    {
        public static bool On = true;
        static readonly Dictionary<string, System.Media.SoundPlayer> all = new Dictionary<string, System.Media.SoundPlayer>();
        public static void Play(string name)
        {
            if (!On) return;
            try
            {
                System.Media.SoundPlayer p;
                if (!all.TryGetValue(name, out p))
                {
                    p = new System.Media.SoundPlayer(new MemoryStream(Ink.Bytes(name + ".wav")));
                    p.Load();
                    all[name] = p;
                }
                p.Play();
            }
            catch (Exception) { On = false; }
        }
    }

    sealed partial class MainForm
    {
        const int W = 1200, H = 720, Near = 56, Top = 78, Scene = 300;

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);
        protected override CreateParams CreateParams { get { CreateParams p = base.CreateParams; p.ClassStyle |= 0x20000; return p; } }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Coins ronds de Windows 11 ; sans effet avant.
            try { int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch (Exception) { }
        }

        // ------------------------------------------------- neige et lumiere

        struct Snow { public float X, Y, R, V, S; }
        readonly Snow[] flakes = new Snow[26];
        readonly Random random = new Random();
        Snow Flake(bool anywhere)
        {
            var f = new Snow();
            f.X = Scene + 180 + (float)random.NextDouble() * (W - Scene - 100);
            f.Y = anywhere ? (float)random.NextDouble() * H : -6;
            f.R = 0.6f + (float)Math.Pow(random.NextDouble(), 4) * 2.4f;
            f.V = 0.22f + f.R * 0.40f;
            f.S = (float)random.NextDouble() * 6.28f;
            return f;
        }

        // Chaque chose qui bouge a un nom, une valeur et un but. Elle s'en approche a chaque image, puis s'arrete.
        sealed class Motion { public float Now, Goal, Pace; }
        readonly Dictionary<string, Motion> motions = new Dictionary<string, Motion>();

        /// Ou en est ce mouvement. La premiere fois, il est deja arrive : rien ne s'agite a l'ouverture.
        float Go(string id, float goal, float pace)
        {
            Motion m;
            if (!motions.TryGetValue(id, out m)) { m = new Motion(); m.Now = goal; motions[id] = m; }
            m.Goal = goal; m.Pace = pace;
            if (!engine.Animate) m.Now = goal;
            return m.Now;
        }
        float Over(string id) { return Go("h:" + id, hot == id ? 1 : 0, .30f); }

        /// La page qui vient de s'ouvrir, de 0 a 1.
        float arrival = 1, burst, night;
        string seen = "play";
        static float Smooth(float v) { v = Math.Max(0, Math.Min(1, v)); return 1 - (1 - v) * (1 - v) * (1 - v); }
        /// Les barres poussent l'une apres l'autre quand leur page s'ouvre.
        float Grow(int i, int count) { return Smooth(arrival * 2.2f - .35f - (count < 2 ? 0 : .85f * i / (count - 1))); }

        /// La lueur dans la glace, de 0 a 1 : elle s'allume quand on vise Jouer, et reste allumee pendant le jeu.
        float ember;

        /// Une image d'animation. Faux quand plus rien ne bouge : la fenetre n'est alors plus redessinee.
        bool Breathe()
        {
            bool live = engine.Animate, moved = false;
            float want = page == "play" && (Busy || (hot == "play" && Ready)) ? 1 : 0;
            moved |= ember != want;
            ember = !live ? want : want > ember ? Math.Min(want, ember + .09f) : Math.Max(want, ember - .05f);
            if (arrival < 1) { arrival = live ? Math.Min(1, arrival + .055f) : 1; moved = true; }
            if (burst > 0) { burst = live ? Math.Max(0, burst - .035f) : 0; moved = true; }
            foreach (Motion m in motions.Values)
            {
                if (m.Now == m.Goal) continue;
                m.Now += (m.Goal - m.Now) * m.Pace;
                if (Math.Abs(m.Goal - m.Now) < .006f * Math.Max(1, Math.Abs(m.Goal))) m.Now = m.Goal;
                moved = true;
            }
            // La neige et l'aurore s'arretent des que la fenetre n'est plus devant : le jeu garde tout le processeur.
            if (!live || Busy || page != "play" || ActiveForm != this) return moved;
            night += .0105f;
            for (int i = 0; i < flakes.Length; i++)
            {
                flakes[i].S += 0.02f;
                flakes[i].Y += flakes[i].V;
                flakes[i].X -= 0.20f + (float)Math.Sin(flakes[i].S) * 0.22f;
                if (flakes[i].Y > H + 6 || flakes[i].X < Scene + 140) flakes[i] = Flake(false);
            }
            return true;
        }

        void Turn(string to)
        {
            if (page == to && (opened == null || to != "sessions")) return;
            if (opened != null) { opened = null; arrival = engine.Animate ? 0 : 1; }
            page = to;
            asked = null; swapped = "";
            if (to == "saves") Gather();
            if (to == "pc" && (checks == null || (DateTime.Now - checkedAt).TotalSeconds > 60)) Examine();
            Sound.Play("page");
        }

        // ------------------------------------------------------- matieres

        Bitmap cold, cold2, warm, slab, slabLit, layer;

        Bitmap Art(string name, int w, int h)
        {
            var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            using (var s = new MemoryStream(Ink.Bytes(name)))
            using (var art = new Bitmap(s))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var a = new ImageAttributes()) { a.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(art, new Rectangle(0, 0, w, h), 0, 0, art.Width, art.Height, GraphicsUnit.Pixel, a); }
            }
            return b;
        }

        /// La scene sort du noir a droite et s'y fond de tous les cotes : le reste de la fenetre est uni.
        void Shade(Bitmap b)
        {
            using (Graphics g = Graphics.FromImage(b))
            {
                g.ScaleTransform(scale, scale);
                Fade(g, new RectangleF(Scene, 0, 470, H), 0f, 255, 0);
                Fade(g, new RectangleF(Scene, 0, W - Scene, 190), 90f, 235, 0);
                Fade(g, new RectangleF(Scene, 330, W - Scene, 259), 90f, 0, 255);
                using (var solid = new SolidBrush(Ink.Back)) { g.FillRectangle(solid, -1, -1, Scene + 2, H + 2); g.FillRectangle(solid, -1, 588, W + 2, H); }
            }
        }

        static void Fade(Graphics g, RectangleF r, float angle, int from, int to)
        {
            using (var b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Ink.Night(from), Ink.Night(to), angle)) { b.WrapMode = WrapMode.TileFlipXY; g.FillRectangle(b, r); }
        }

        /// Prepare une fois les images de fond, et leur version givree pour les panneaux.
        void Materials()
        {
            if (cold != null) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            cold = Art("froid.jpg", w, h); Shade(cold);
            cold2 = Art("aurore.jpg", w, h); Shade(cold2);
            warm = Art("chaud.jpg", w, h); Shade(warm);
            layer = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            slab = Art("bouton.jpg", (int)(PlayW * scale), (int)(PlayH * scale));
            slabLit = Art("bouton-chaud.jpg", (int)(PlayW * scale), (int)(PlayH * scale));
        }

        /// Une image avec une transparence : la lumiere qui monte dans la glace.
        static void Blend(Graphics g, Bitmap b, RectangleF to, RectangleF from, float alpha)
        {
            using (var a = new ImageAttributes())
            {
                var m = new ColorMatrix();
                m.Matrix33 = alpha;
                a.SetColorMatrix(m);
                g.DrawImage(b, Rectangle.Round(to), from.X, from.Y, from.Width, from.Height, GraphicsUnit.Pixel, a);
            }
        }

        // ------------------------------------------------------- ecriture

        void Put(string id, RectangleF at, Action click)
        {
            var s = new Spot();
            s.Id = id; s.At = at; s.Click = click;
            spots.Add(s);
        }

        static readonly StringFormat Tight = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip };
        static float Put(Graphics g, string text, Font f, Color color, float x, float y)
        {
            using (var b = new SolidBrush(color)) g.DrawString(text, f, b, x, y, Tight);
            return x + g.MeasureString(text, f, 4000, Tight).Width;
        }
        static float Write(Graphics g, string text, float px, bool bold, Color color, float x, float y) { return Put(g, text, Ink.Font(px, bold), color, x, y); }
        static float Title(Graphics g, string text, float px, Color color, float x, float y) { return Put(g, text, Ink.Title(px), color, x, y); }
        static float Wide(Graphics g, string text, Font f) { return g.MeasureString(text, f, 4000, Tight).Width; }
        static void Centre(Graphics g, string text, Font f, Color color, RectangleF r)
        {
            SizeF s = g.MeasureString(text, f, 4000, Tight);
            Put(g, text, f, color, r.X + (r.Width - s.Width) / 2, r.Y + (r.Height - s.Height) / 2);
        }
        static void RightOf(Graphics g, string text, float px, bool bold, Color color, float right, float y) { Write(g, text, px, bold, color, right - Wide(g, text, Ink.Font(px, bold)), y); }
        static void Para(Graphics g, string text, float px, Color color, RectangleF r) { using (var b = new SolidBrush(color)) g.DrawString(text, Ink.Font(px, false), b, r); }
        static string Cut(Graphics g, string text, Font f, float max)
        {
            if (Wide(g, text, f) <= max) return text;
            while (text.Length > 4 && Wide(g, text + "…", f) > max) text = text.Substring(0, text.Length - 1).TrimEnd();
            return text + "…";
        }
        static void Fill(Graphics g, GraphicsPath p, Color c) { using (var b = new SolidBrush(c)) g.FillPath(b, p); }
        static void Stroke(Graphics g, GraphicsPath p, Color c, float w) { using (var pen = new Pen(c, w)) g.DrawPath(pen, p); }
        static void Line(Graphics g, float x, float y, float to, int strength) { using (var p = new Pen(Ink.Edge(strength))) g.DrawLine(p, x, y, to, y); }

        void Ring(Graphics g, string id, RectangleF r)
        {
            if (focus != id || !showFocus) return;
            r.Inflate(4, 4);
            using (GraphicsPath p = Ink.Round(r, 8)) Stroke(g, p, Ink.Text, 1.8f);
        }

        /// Le grand titre, sur une ou deux lignes, aussi gros que la place le permet. Rend le bas du texte.
        static float Headline(Graphics g, string text, float x, float y, float max)
        {
            string[] words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (float size = 104; ; size -= 4)
            {
                Font f = Ink.Title(size);
                var lines = new List<string>();
                foreach (string w in words)
                {
                    string longer = lines.Count == 0 ? w : lines[lines.Count - 1] + " " + w;
                    if (lines.Count > 0 && Wide(g, longer, f) <= max) lines[lines.Count - 1] = longer; else lines.Add(w);
                }
                bool fits = lines.Count <= 2;
                foreach (string l in lines) fits &= Wide(g, l, f) <= max;
                if (!fits && size > 44) continue;
                foreach (string l in lines) { Put(g, l, f, Ink.Text, x - size * .03f, y); y += size * .92f; }
                return y;
            }
        }

        static string Span(int seconds)
        {
            int m = Math.Max(1, seconds / 60);
            return m < 60 ? m + " min" : (m / 60) + " h " + (m % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        static string When(DateTime t)
        {
            int days = (int)(DateTime.Today - t.Date).TotalDays;
            string hour = t.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (days == 0) return T.S("aujourd'hui à ", "today at ") + hour;
            if (days == 1) return T.S("hier à ", "yesterday at ") + hour;
            return t.ToString(T.S("d MMMM 'à' HH:mm", "MMMM d 'at' HH:mm"), CultureInfo.CurrentCulture);
        }
        static string Whole(double v) { return v.ToString("0", CultureInfo.CurrentCulture); }

        // ------------------------------------------------------- affichage

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Materials();
            bool home = page == "play";
            if (seen != page) { seen = page; arrival = engine.Animate ? 0 : 1; }
            if (home) g.DrawImageUnscaled(ember >= 1 ? warm : cold, 0, 0); else g.Clear(Ink.Back);
            if (home && ember < 1)
            {
                // L'aurore glisse lentement d'une forme a l'autre ; seul le ciel est melange.
                float sky = .5f - .5f * (float)Math.Cos(night);
                // Des pixels entiers : sinon l'image serait reechantillonnee, donc floue.
                int wall = (int)Math.Ceiling(Scene * scale), low = (int)(480 * scale);
                var up = new RectangleF(wall, 0, cold.Width - wall, low);
                if (sky > .01f) Blend(g, cold2, up, up, sky);
                // Seule la grappe et son reflet s'allument : inutile de melanger toute la fenetre.
                var r = new RectangleF(wall, 0, warm.Width - wall, (int)(590 * scale));
                if (ember > 0) Blend(g, warm, r, r, ember * ember * (3 - 2 * ember));
            }
            g.ScaleTransform(scale, scale);
            Crisp(g);
            spots.Clear();
            if (home && !Busy && engine.Animate)
                foreach (Snow f in flakes)
                    using (var b = new SolidBrush(Color.FromArgb((int)(60 + 90 * f.R / 3f), 228, 244, 250))) g.FillEllipse(b, f.X - f.R, f.Y - f.R, f.R * 2, f.R * 2);
            if (burst > 0)
                using (var p = new GraphicsPath())
                {
                    // Au lancement, la lumiere deborde de la glace.
                    float k = Smooth(1 - burst), w = 300 + 900 * k;
                    p.AddEllipse(900 - w, 420 - w * .75f, w * 2, w * 1.5f);
                    using (var b = new PathGradientBrush(p)) { b.CenterColor = Color.FromArgb((int)(210 * burst * burst), 255, 226, 184); b.SurroundColors = new[] { Color.FromArgb(0, 255, 180, 110) }; g.SetClip(new RectangleF(0, Top, W, H - Top)); g.FillPath(b, p); g.ResetClip(); }
                }
            Header(g);
            float seenBy = Smooth(arrival * 1.9f);
            if (seenBy < 1)
            {
                // La page arrive en glissant : elle est dessinee a part, puis posee avec sa transparence.
                using (Graphics l = Graphics.FromImage(layer)) { l.Clear(home ? Color.Transparent : Color.FromArgb(0, Ink.Back)); l.ScaleTransform(scale, scale); Crisp(l); Body(l); }
                int slide = (int)((1 - seenBy) * 18 * scale), from = (int)Math.Ceiling((Top + 1) * scale);
                g.ResetTransform();
                var r = new RectangleF(0, from, layer.Width, layer.Height - from);
                Blend(g, layer, new RectangleF(slide, from, r.Width, r.Height), r, seenBy);
                g.ScaleTransform(scale, scale);
            }
            else Body(g);
            WindowButton(g, "min", W - 94, delegate { WindowState = FormWindowState.Minimized; });
            WindowButton(g, "close", W - 54, delegate { Close(); });
        }

        static void Crisp(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias; }

        void Body(Graphics g)
        {
            if (page == "play") { if (Playing) Live(g); else Home(g); Deck(g); return; }
            if (page == "game") Game(g);
            else if (page == "saves") SavesPage(g);
            else if (page == "sessions") Sessions(g);
            else if (page == "pc") Health(g);
            else Settings(g);
        }

        static void Logo(Graphics g, float x, float y, float k)
        {
            Func<float, float, PointF> at = delegate(float a, float b) { return new PointF(x + a * k, y + b * k); };
            using (var dark = new SolidBrush(Color.FromArgb(74, 150, 182))) g.FillPolygon(dark, new[] { at(0, 13), at(10, 0), at(10, 11), at(10, 28), at(2, 28) });
            using (var light = new SolidBrush(Ink.Text)) g.FillPolygon(light, new[] { at(10, 0), at(20, 9), at(10, 12) });
            using (var mid = new SolidBrush(Ink.Ice)) g.FillPolygon(mid, new[] { at(10, 12), at(20, 9), at(19, 28), at(10, 28) });
        }

        void Header(Graphics g)
        {
            Logo(g, Near, 22, 1.15f);
            Title(g, "Cryonix", 32, Ink.Text, Near + 34, 20);
            float x = Near + 176;
            x = Door(g, "play", T.S("Jouer", "Play"), x);
            x = Door(g, "saves", T.S("Sauvegardes", "Saves"), x);
            x = Door(g, "game", T.S("Ma partie", "My game"), x);
            x = Door(g, "sessions", "Sessions", x);
            x = Door(g, "pc", T.S("Bilan", "Check"), x);
            Door(g, "settings", T.S("Réglages", "Settings"), x);
            Line(g, 0, Top, W, 26);
        }

        float Door(Graphics g, string id, string text, float x)
        {
            bool on = page == id;
            string tab = "tab:" + id;
            Font f = Ink.Font(18, true);
            float w = Wide(g, text, f);
            var r = new RectangleF(x, 21, w + 36, 38);
            if (on) using (GraphicsPath p = Ink.Slope(new RectangleF(Go("door", x, .34f), 21, Go("doorw", w + 36, .34f), 38))) Icy(g, p);
            Centre(g, text, f, on ? Ink.Deep : Mix(Ink.Muted, Ink.Text, Over(tab)), r);
            Ring(g, tab, r);
            Put(tab, r, delegate { Turn(id); });
            return x + w + 40;
        }

        /// La glace eclairee : la seule matiere claire de la fenetre.
        static void Icy(Graphics g, GraphicsPath p)
        {
            RectangleF r = p.GetBounds();
            using (var b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Color.FromArgb(205, 242, 251), Color.FromArgb(120, 200, 226), 60f)) g.FillPath(b, p);
        }

        /// Un bouton qui compte : une plaque penchee.
        void Slope(Graphics g, string id, string text, RectangleF r, bool bright, Action click)
        {
            float over = Busy ? 0 : Over(id);
            using (GraphicsPath p = Ink.Slope(r))
            {
                if (bright && !Busy) { Icy(g, p); if (over > 0) Fill(g, p, Color.FromArgb((int)(70 * over), 255, 255, 255)); }
                else { Fill(g, p, Ink.Edge(20)); Stroke(g, p, Ink.Edge(60), 1f); }
            }
            Centre(g, text, Ink.Font(17, true), Busy ? Ink.Faint : bright ? Ink.Deep : Ink.Text, r);
            Ring(g, id, r);
            if (!Busy) Put(id, r, click);
        }

        static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        void WindowButton(Graphics g, string id, float x, Action click)
        {
            var r = new RectangleF(x, 23, 38, 32);
            if (hot == id) using (GraphicsPath p = Ink.Round(r, 8)) Fill(g, p, Ink.Edge(48));
            using (var pen = new Pen(hot == id ? Ink.Text : Ink.Muted, 1.6f))
            {
                float cx = r.X + 19, cy = r.Y + 16;
                if (id == "min") g.DrawLine(pen, cx - 6, cy, cx + 6, cy);
                else { g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5); g.DrawLine(pen, cx - 5, cy + 5, cx + 5, cy - 5); }
            }
            Ring(g, id, r);
            Put(id, r, click);
        }

        // ---- page Jouer

        void Home(Graphics g)
        {
            if (preparing || building || bench != null)
            {
                float low = Headline(g, bench != null ? T.S("Mesure en cours", "Benchmark running") : building ? T.S("Moteur en cours", "Building engine") : T.S("Shaders en cours", "Building shaders"), Near - 2, 128, 520);
                Write(g, status, 18, false, Ink.Ice, Near, low + 14);
                if (building && buildLine.Length > 0) Write(g, Cut(g, buildLine, Ink.Font(15, false), 460), 15, false, Ink.Muted, Near, low + 46);
                return;
            }
            string mission = story.Current;
            float y = Headline(g, mission.Length > 0 ? mission : T.S("Prêt à jouer", "Ready to play"), Near - 2, 128, 520) + 18;
            if (mission.Length > 0)
            {
                float to = Write(g, T.S("Sauvegardée ", "Saved ") + When(story.Saved), 17, false, Ink.Text, Near, y) + 18;
                Link(g, "change", T.S("Changer", "Change"), to, y, delegate { Turn("saves"); });
            }
            else Write(g, engine.SoftRt ? engine.Card.Replace("NVIDIA ", "") + T.S(", éclairage adapté", ", adapted lighting") : engine.Rtx ? engine.Card.Replace("NVIDIA ", "") + (engine.InInt8 ? ", DLSS INT8" : ", DLSS") : engine.Card, 17, false, Ink.Text, Near, y);
            y += 48;
            if (updateReady)
            {
                Write(g, T.S("Une nouvelle version du moteur est prête.", "A new engine version is ready."), 17, true, Ink.Ember, Near, y);
                Write(g, T.S("Compte une dizaine de minutes.", "Allow about ten minutes."), 15, false, Ink.Muted, Near, y + 25);
                Small(g, "update", T.S("Installer", "Install"), new RectangleF(Near, y + 56, 116, 38), Build);
                return;
            }
            if (updater.Found != null)
            {
                Manifest m = updater.Found;
                Write(g, m.Version == updater.Mine ? T.S("Le moteur 0.9.0 est disponible.", "Engine 0.9.0 is available.") : "Cryonix " + m.Version + T.S(" est disponible.", " is available."), 17, true, Ink.Ember, Near, y);
                float line = y + 25;
                if (m.Notes.Length > 0) { Write(g, Cut(g, m.Notes, Ink.Font(15, false), 460), 15, false, Ink.Muted, Near, line); line += 22; }
                Write(g, m.Shaders ? T.S("Le moteur change : les shaders seront refaits, c'est long.", "The engine changes: shaders will be rebuilt, it takes a while.")
                    : T.S("Quelques secondes, puis Cryonix redémarre.", "A few seconds, then Cryonix restarts."), 15, false, Ink.Muted, Near, line);
                Small(g, "maj", updating ? T.S("Installation…", "Installing…") : T.S("Installer", "Install"), new RectangleF(Near, line + 31, 150, 38), InstallUpdate);
                return;
            }
            if (settled && mission.Length == 0 && vodkaSaves) { Link(g, "change", T.S("Reprendre ma partie de Vodka", "Continue my Vodka save"), Near, y, delegate { Turn("saves"); }); return; }
            if (!settled || history.All.Count == 0) return;
            Session s = history.All[history.All.Count - 1];
            float x = Write(g, Span(s.Seconds), 17, true, Ink.Text, Near, y);
            x = Write(g, T.S(" à ", " at "), 17, false, Ink.Muted, x, y);
            x = Write(g, Whole(s.Fps) + " FPS", 17, true, Ink.Text, x, y);
            x = Write(g, T.S(" et ", " and "), 17, false, Ink.Muted, x, y);
            x = Write(g, Whole(s.CutsPerHour), 17, true, Ink.Text, x, y);
            Write(g, T.S(" coupures par heure", " stutters per hour"), 17, false, Ink.Muted, x, y);
            string than = history.All.Count < 2 ? "" : s.Against(history.All[history.All.Count - 2]);
            if (than.Length > 0) Write(g, than, 15, false, s.CutsPerHour <= history.All[history.All.Count - 2].CutsPerHour * 1.1 ? Ink.Muted : Ink.Ember, Near, y + 27);
            Link(g, "last", T.S("Voir le détail", "See details"), Near, y + (than.Length > 0 ? 56 : 30), delegate { Open(s); });
        }

        /// Une action discrete : du texte souligne.
        void Link(Graphics g, string id, string text, float x, float y, Action click)
        {
            float over = Over(id), w = Wide(g, text, Ink.Font(17, true));
            Color c = Mix(Ink.Ice, Ink.Text, over);
            Write(g, text, 17, true, c, x, y);
            using (var p = new Pen(Color.FromArgb((int)(110 + 145 * over), c))) g.DrawLine(p, x, y + 23, x + w, y + 23);
            var r = new RectangleF(x - 6, y - 5, w + 12, 34);
            Ring(g, id, r);
            Put(id, r, click);
        }

        static float Figure(Graphics g, string value, string label, float x, float y)
        {
            float a = Title(g, value, 46, Ink.Text, x, y);
            float b = Write(g, label, 15, false, Ink.Muted, x + 1, y + 50);
            return Math.Max(a, b) + 34;
        }

        void Live(Graphics g)
        {
            float fps; bool world; int card, budget, cuts, seconds; float[] recent;
            meter.Live(out fps, out world, out card, out budget, out cuts, out seconds, out recent);
            if (!world && recent.Length == 0)
            {
                bool many = toMake > 200;
                float y = Headline(g, many ? T.S("Shaders en cours", "Building shaders") : T.S("Le jeu démarre", "Starting"), Near - 2, 128, 520) + 14;
                Write(g, T.S("Attends la fin avant de jouer.", "Wait for the end before playing."), 18, false, Ink.Ember, Near, y);
                if (!many) return;
                float to = Figure(g, toMake.ToString("N0", CultureInfo.CurrentCulture), T.S("restants", "left"), Near, y + 48);
                to = Figure(g, minutes < 0 ? "…" : Span(minutes * 60), T.S("environ", "about"), to, y + 48);
                Figure(g, ramFree > 0 ? Gb(ramFree) : "-", T.S("RAM libre", "RAM free"), to, y + 48);
                Write(g, T.S("Tu peux réduire Cryonix : la barre des tâches garde le compte.", "You can minimise Cryonix: the taskbar keeps the count."), 15, false, Ink.Muted, Near, y + 138);
                return;
            }
            float end = Title(g, world ? Whole(fps) : T.S("Pause", "Paused"), 132, Ink.Text, Near - 5, 92);
            if (world)
            {
                Write(g, T.S("FPS réels", "real FPS"), 20, true, Ink.Text, end + 18, 160);
                if (engine.FrameGen) Write(g, T.S("environ ", "about ") + Whole(fps * 2) + T.S(" à l'écran avec le ×2", " on screen with ×2"), 15, false, Ink.Muted, end + 18, 188);
            }
            var box = new RectangleF(Near, 244, 500, 138);
            Graph(g, recent, new RectangleF(box.X, box.Y + 14, box.Width - 40, box.Height - 28));
            float x = Figure(g, Span(seconds), T.S("en jeu", "played"), Near, 408);
            x = Figure(g, cuts.ToString(CultureInfo.CurrentCulture), T.S("coupures", "stutters"), x, 408);
            x = Figure(g, ramFree > 0 ? Gb(ramFree) : "-", T.S("RAM libre", "RAM free"), x, 408);
            if (budget > 0) Figure(g, (100 * card / budget) + " %", T.S("mémoire carte", "video memory"), x, 408);
            if (engine.InLab)
                Write(g, haze != null ? T.S("Test de la fumée, ne touche à rien : ", "Haze test, hands off: ") + hazeStep + " / " + Haze.Steps
                    : hazeDone > 0 ? T.S("Test terminé. Tu peux en refaire un ailleurs avec F3.", "Test done. Press F3 elsewhere for another one.")
                    : T.S("Dès que la fumée est là, appuie sur F3 et lâche tout. Le test dure une minute.", "As soon as there is haze, press F3 and let go. The test takes a minute."), 15, true, Ink.Ember, Near, 506);
            else if (engine.CanClearAir && marks == 0)
                Write(g, engine.ClearAir ? T.S("Fumée enlevée. F3 la remet pour comparer, F2 marque un défaut.", "Haze removed. F3 brings it back to compare, F2 marks a glitch.")
                    : T.S("Fumée du jeu. F3 l'enlève, F2 marque un défaut.", "The game's haze. F3 removes it, F2 marks a glitch."), 15, false, Ink.Muted, Near, 506);
            else Write(g, marks == 0 ? T.S("Un défaut à l'image ? F2 en jeu garde une capture et l'heure.", "Something looks wrong? F2 in game keeps a screenshot and the time.")
                : marks + (marks == 1 ? T.S(" défaut marqué avec F2", " moment marked with F2") : T.S(" défauts marqués avec F2", " moments marked with F2")), 15, false, Ink.Muted, Near, 506);
        }

        static void Graph(Graphics g, float[] v, RectangleF r)
        {
            foreach (int line in new[] { 10, 20, 30 })
            {
                float y = r.Bottom - r.Height * line / 34f;
                Line(g, r.X, y, r.Right, 46);
                Write(g, line.ToString(CultureInfo.InvariantCulture), 13, false, Ink.Faint, r.Right + 8, y - 8);
            }
            if (v.Length < 2) return;
            var top = new PointF[v.Length];
            for (int i = 0; i < v.Length; i++)
                top[i] = new PointF(r.Right - (v.Length - 1 - i) * r.Width / 59f, r.Bottom - r.Height * Math.Min(34, v[i]) / 34f);
            using (var area = new GraphicsPath())
            {
                area.AddLines(top);
                area.AddLine(top[top.Length - 1].X, r.Bottom, top[0].X, r.Bottom);
                area.CloseFigure();
                using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Color.FromArgb(120, Ink.Ember), Color.FromArgb(0, Ink.Ember), 90f)) g.FillPath(b, area);
            }
            using (var p = new Pen(Ink.Ember, 2.2f)) { p.LineJoin = LineJoin.Round; g.DrawLines(p, top); }
        }

        const int PlayW = 280, PlayH = 76;

        void Deck(Graphics g)
        {
            Line(g, 0, 590, W, 26);
            var play = new RectangleF(Out - PlayW - 8, 616, PlayW, PlayH);
            bool go = Ready && !Busy;
            string text = stopping ? T.S("Arrêt…", "Stopping…") : Busy ? T.S("Arrêter", "Stop") : Ready ? T.S("Jouer", "Play") : T.S("Choisir le jeu", "Choose game");
            using (GraphicsPath shape = Ink.Slope(play))
            {
                if (go)
                {
                    GraphicsState keep = g.Save();
                    g.SetClip(shape);
                    var all = new RectangleF(0, 0, slab.Width, slab.Height);
                    RectangleF wide = play; wide.Inflate(10, 3);
                    Blend(g, slab, wide, all, 1);
                    if (ember > 0) Blend(g, slabLit, wide, all, ember);
                    g.Restore(keep);
                    Stroke(g, shape, Color.FromArgb(210, 255, 255, 255), 1.4f);
                    Centre(g, text, Ink.Title(50), Ink.Deep, play);
                }
                else
                {
                    Fill(g, shape, Ink.Edge(hot == "play" ? 44 : 24));
                    Stroke(g, shape, Ink.Edge(120), 1.2f);
                    Centre(g, text, Ink.Title(34), Ink.Text, play);
                }
            }
            Ring(g, "play", play);
            Put("play", play, delegate { if (Busy) Stop(); else if (Ready) Start(false); else ChooseFolder(); });

            Profile now = Engine.Find(engine.ProfileId);
            float x = Near - 14;
            foreach (Profile p in Engine.Profiles)
            {
                bool on = p == now;
                string id = "p:" + p.Id, pick = p.Id;
                float w = Wide(g, p.Name, Ink.Font(17, true));
                var r = new RectangleF(x, 610, w + 32, 36);
                if (on) using (GraphicsPath plate = Ink.Slope(new RectangleF(Go("prof", x, .34f), 610, Go("profw", w + 32, .34f), 36))) { Fill(g, plate, Color.FromArgb(38, Ink.Ice)); Stroke(g, plate, Color.FromArgb(190, Ink.Ice), 1.2f); }
                Centre(g, p.Name, Ink.Font(17, true), on ? Ink.Text : Mix(Ink.Muted, Ink.Text, Over(id)), r);
                Ring(g, id, r);
                if (!Busy) Put(id, r, delegate { if (engine.ProfileId != pick) Sound.Play("oui"); engine.ProfileId = pick; TrySave(); });
                x += w + 38;
            }
            float room = play.X - Near - 30;
            Write(g, Cut(g, now.About, Ink.Font(15, false), room), 15, false, Ink.Muted, Near, 656);
            string line = preparing || building || bench != null ? "" : status;
            if (!Busy && heavy.Length > 0) line += (line.Length > 0 ? " " : "") + T.S("Encore ouverts : ", "Still open: ") + heavy;
            Write(g, Cut(g, line, Ink.Font(15, false), room), 15, false, warn ? Ink.Ember : Ink.Muted, Near, 680);
        }

        // ---- page Ma partie

        static readonly float In = Near, Out = W - Near;

        void Game(Graphics g)
        {
            const float right = 700;
            if (!settled) return;
            Mission[] missions; string now;
            if (!Monitor.TryEnter(story, 50)) { Later(Invalidate); return; }
            try { missions = story.All.ToArray(); now = story.Current; } finally { Monitor.Exit(story); }

            int longest = 0, week = 0;
            foreach (Session s in history.All) longest = Math.Max(longest, s.Seconds);
            for (int i = 0; i < 7; i++) week += history.On(DateTime.Today.AddDays(-i));
            float x = Figure(g, history.All.Count == 0 ? "0" : Span(history.Played()), T.S("de jeu avec Cryonix", "played with Cryonix"), In, 112);
            x = Figure(g, week == 0 ? "0" : Span(week), T.S("ces 7 jours", "last 7 days"), x, 112);
            Figure(g, longest == 0 ? "-" : Span(longest), T.S("plus longue session", "longest session"), x, 112);

            Write(g, T.S("Temps de jeu par jour", "Play time per day"), 18, true, Ink.Text, In, 224);
            const int days = 11;
            const float top = 262, floor = 580, step = 52;
            int most = 3600;
            for (int i = 0; i < days; i++) most = Math.Max(most, history.On(DateTime.Today.AddDays(-i)));
            Line(g, In, floor, In + days * step - 20, 70);
            for (int i = 0; i < days; i++)
            {
                DateTime day = DateTime.Today.AddDays(i - days + 1);
                int sec = history.On(day);
                float left = In + i * step, high = (floor - top - 22) * sec / most;
                float grown = Grow(i, days);
                if (sec > 0 && grown > 0)
                {
                    // Chaque jour est un cristal, aussi haut que le temps joue.
                    high = Math.Max(8, high) * grown;
                    PointF[] body = Ink.Shard(left, floor - high, step - 20, high);
                    float shoulder = Math.Min(high * .30f, 12);
                    body[0].Y = floor - high + shoulder; body[3 - 1].Y = floor - high + shoulder * .7f;
                    using (var b = new LinearGradientBrush(new RectangleF(left - 1, floor - high - 1, step, high + 2), Ink.Ice, Color.FromArgb(70, 60, 150, 190), 90f)) g.FillPolygon(b, body);
                    using (var b = new SolidBrush(Color.FromArgb(70, 255, 255, 255))) g.FillPolygon(b, new[] { body[1], body[2], body[3], new PointF(body[1].X, floor) });
                    string t = sec < 3600 ? Math.Max(1, sec / 60) + " m" : (sec / 3600) + "h" + (sec % 3600 / 60).ToString("00", CultureInfo.InvariantCulture);
                    Centre(g, t, Ink.Font(13, false), Ink.Muted, new RectangleF(left - 10, floor - high - 20, step, 15));
                }
                Centre(g, day.Day.ToString(CultureInfo.InvariantCulture), Ink.Font(14, i == days - 1), i == days - 1 ? Ink.Text : Ink.Faint, new RectangleF(left, floor + 8, step - 20, 16));
            }
            Para(g, T.S("Le jeu chiffre ses sauvegardes : le pourcentage et le chapitre ne sont pas lisibles.", "The game encrypts its saves: percentage and chapter cannot be read."), 14, Ink.Faint, new RectangleF(In - 3, 640, 540, 44));

            Write(g, T.S("Journal des missions", "Mission log"), 18, true, Ink.Text, right, 116);
            float y = 156;
            for (int i = missions.Length - 1; i >= 0 && y < 620; i--, y += 58)
            {
                bool last = missions[i].Name == now;
                if (i > 0 && y + 58 < 620) using (var p = new Pen(Ink.Edge(60))) g.DrawLine(p, right + 5, y + 34, right + 5, y + 56);
                using (var b = new SolidBrush(last ? Ink.Ember : Ink.Ice)) g.FillPolygon(b, Ink.Shard(right + 1, y + 6, 8, 22));
                Write(g, Cut(g, missions[i].Name, Ink.Font(18, true), Out - right - 28), 18, true, Ink.Text, right + 26, y);
                int at = history.Played(missions[i].At);
                Write(g, When(missions[i].At) + (at < 60 ? "" : T.S(", après ", ", after ") + Span(at) + T.S(" de jeu", " of play")), 15, false, Ink.Muted, right + 26, y + 24);
            }
            if (missions.Length == 0) Para(g, T.S("Aucune sauvegarde trouvée. Le journal se remplit tout seul pendant que tu joues.", "No save found. The log fills itself in while you play."), 16, Ink.Muted, new RectangleF(right - 3, y, Out - right, 60));
            else if (missions.Length < 5) Para(g, T.S("Il se remplit tout seul : Cryonix regarde ta sauvegarde chaque minute pendant que tu joues.", "It fills itself in: Cryonix checks your save every minute while you play."), 14, Ink.Faint, new RectangleF(right - 3, 640, Out - right, 44));
        }

        // ---- page Sessions

        void Sessions(Graphics g)
        {
            if (opened != null && settled) { Detail(g); return; }
            if (!settled) return;
            if (history.All.Count == 0)
            {
                Write(g, T.S("Joue au moins trois minutes et ta session apparaîtra ici.", "Play at least three minutes and your session will show up here."), 18, false, Ink.Muted, In, 116);
                return;
            }
            // Les coupures, session apres session : c'est elles qu'on cherche a faire baisser.
            List<Session> real = history.All.FindAll(delegate(Session s) { return s.Seconds >= 600; });
            int from = Math.Max(0, real.Count - 16);
            const float top = 138, floor = 286;
            float x = In, step = Math.Min(68, (Out - In) / Math.Max(1, real.Count - from));
            Write(g, T.S("Coupures par heure", "Stutters per hour"), 18, true, Ink.Text, In, 110);
            float key = Out - 260;
            Dot(g, Ink.Ice, key, 112); key = Write(g, T.S("moteur 0.7.5", "engine 0.7.5"), 15, false, Ink.Muted, key + 14, 111) + 20;
            Dot(g, Ink.Ember, key, 112); Write(g, T.S("moteur 0.8.1 ou 0.9.0", "engine 0.8.1 or 0.9.0"), 15, false, Ink.Muted, key + 14, 111);
            double most = 100;
            for (int i = from; i < real.Count; i++) most = Math.Max(most, Math.Min(600, real[i].CutsPerHour));
            Line(g, In, floor, Out, 70);
            for (int i = from; i < real.Count; i++, x += step)
            {
                double v = real[i].CutsPerHour;
                float high = Math.Max(3, (float)((floor - top - 18) * Math.Min(most, v) / most)) * Math.Max(.02f, Grow(i - from, real.Count - from)), w = Math.Min(44, step - 14);
                Color c = real[i].Motor == "0.8.1" || real[i].Motor == "0.9.0" ? Ink.Ember : Ink.Ice;
                using (var b = new LinearGradientBrush(new RectangleF(x - 1, floor - high - 1, w + 2, high + 2), c, Color.FromArgb(60, c), 90f)) g.FillRectangle(b, x, floor - high, w, high);
                Centre(g, Whole(v), Ink.Font(14, i == real.Count - 1), i == real.Count - 1 ? Ink.Text : Ink.Muted, new RectangleF(x - 10, floor - high - 18, w + 20, 15));
            }

            float[] col = { In, In + 250, In + 370, In + 500, In + 620, In + 860, Out };
            string[] head = { T.S("Date", "Date"), T.S("Durée", "Length"), T.S("Profil", "Profile"), T.S("Moteur", "Engine"), T.S("FPS réels", "Real FPS"), T.S("Coupures / h", "Stutters / h"), T.S("RAM mini", "Lowest RAM") };
            for (int i = 0; i < col.Length; i++) if (i < 6) Write(g, head[i], 15, false, Ink.Faint, col[i], 316); else RightOf(g, head[i], 15, false, Ink.Faint, col[i], 316);
            float y = 340;
            for (int i = history.All.Count - 1; i >= 0 && y < 640; i--, y += 40)
            {
                Session s = history.All[i];
                Line(g, In, y, Out, 34);
                string row = "row:" + i;
                var whole = new RectangleF(In - 12, y + 1, Out - In + 24, 38);
                float over = Over(row);
                if (over > 0) using (GraphicsPath p = Ink.Round(whole, 8)) Fill(g, p, Ink.Edge((int)(26 * over)));
                Ring(g, row, whole);
                Put(row, whole, delegate { Open(s); });
                string date = When(s.Start);
                Write(g, char.ToUpper(date[0], CultureInfo.CurrentCulture) + date.Substring(1), 16, true, Ink.Text, col[0], y + 10);
                Write(g, Span(s.Seconds), 16, false, Ink.Text, col[1], y + 10);
                Write(g, Engine.Find(s.Profile).Name, 16, false, Ink.Text, col[2], y + 10);
                Write(g, s.Motor.Length == 0 ? "-" : s.Motor, 16, false, s.Motor == "0.8.1" || s.Motor == "0.9.0" ? Ink.Ember : Ink.Text, col[3], y + 10);
                Write(g, Whole(s.Fps), 16, true, Ink.Text, col[4], y + 10);
                // La barre va jusqu'a 30 FPS ; le trait marque les pires moments.
                float bar = 160, bx = col[4] + 32;
                using (var b = new SolidBrush(Ink.Edge(40))) g.FillRectangle(b, bx, y + 19, bar, 4);
                using (var b = new SolidBrush(Ink.Ice)) g.FillRectangle(b, bx, y + 19, bar * (float)Math.Min(30, s.Fps) / 30f, 4);
                using (var b = new SolidBrush(Ink.Text)) g.FillRectangle(b, bx + bar * (float)Math.Min(30, s.Low) / 30f - 1, y + 14, 2, 14);
                Write(g, Whole(s.CutsPerHour), 16, false, Ink.Text, col[5], y + 10);
                RightOf(g, s.RamMin == 0 ? "-" : Gb(s.RamMin / 1024.0), 16, false, s.RamMin > 0 && s.RamMin < 1024 ? Ink.Ember : Ink.Text, col[6], y + 10);
            }
            Write(g, T.S("Clique sur une session pour son graphique. Le trait blanc marque les pires moments, une coupure bloque l'image plus de 0,1 seconde.", "Click a session for its graph. The white mark shows the worst moments; a stutter freezes the picture for over 0.1 second."), 14, false, Ink.Faint, In, 688);
        }

        static void Dot(Graphics g, Color c, float x, float y) { using (var b = new SolidBrush(c)) g.FillPolygon(b, Ink.Shard(x, y, 7, 15)); }

        // ---- page Reglages

        string part = "image";

        void Settings(Graphics g)
        {
            float x = In;
            x = Chapter(g, "image", T.S("Image", "Picture"), x);
            x = Chapter(g, "engine", T.S("Moteur", "Engine"), x);
            x = Chapter(g, "game", T.S("Jeu et Discord", "Game and Discord"), x);
            x = Chapter(g, "self", "Cryonix", x);
            x = Chapter(g, "files", T.S("Dossiers", "Folders"), x);
            Chapter(g, "credits", T.S("Crédits", "Credits"), x);
            Line(g, In, 142, Out, 28);
            float y = 150;
            if (part == "credits") { Credits(g); return; }
            if (part == "image")
            {
                y = Switch(g, "fg", y, engine.FrameGen, T.S("Images ×2", "Frames ×2"), T.S("Deux fois plus fluide à l'œil, avec de légers défauts en mouvement.", "Looks twice as smooth, with slight artifacts in motion."), delegate { engine.FrameGen = !engine.FrameGen; });
                y = Switch(g, "auto", y, engine.AutoDetail, T.S("Détails automatiques", "Automatic detail"), T.S("Baisse le décor lointain quand les FPS chutent.", "Lowers distant scenery when FPS drop."), delegate { engine.AutoDetail = !engine.AutoDetail; });
                y = Switch(g, "fps", y, engine.ShowFps, T.S("Compteur de FPS dans le jeu", "FPS counter in game"), T.S("F9 en jeu : petit, complet, puis masqué.", "F9 in game: small, full, then hidden."), delegate { engine.ShowFps = !engine.ShowFps; });
                if (engine.In90) y = Switch(g, "aniso", y, engine.Aniso, T.S("Routes nettes (filtrage 16x)", "Sharp roads (16x filtering)"), T.S("Routes et sols nets de loin. Change au prochain lancement et refait quelques shaders.", "Roads and floors stay sharp far away. Applies at next launch and rebuilds a few shaders."), delegate { engine.Aniso = !engine.Aniso; });
                if (engine.CanLightFg) y = Switch(g, "light", y, engine.LightFg, T.S("Images ×2 légères, à l'essai", "Light frames ×2, on trial"), T.S("Un autre générateur, qui prend moins de mémoire. F4 en jeu pour comparer.", "Another generator, which takes less memory. F4 in game to compare."), delegate { engine.LightFg = !engine.LightFg; engine.TellFg(); });
                if (engine.CanInt8) y = Switch(g, "int8", y, engine.Int8, T.S("DLSS accéléré (INT8)", "Accelerated DLSS (INT8)"), T.S("Non officiel, pour RTX 20/30 : DLSS plus rapide et images ×2 de DLSS. Refait les shaders. S'il plante, coupe-le.", "Unofficial, for RTX 20/30: faster DLSS and DLSS frames ×2. Rebuilds shaders. If it crashes, turn it off."), delegate { engine.Int8 = !engine.Int8; });
                if (engine.CanClearAir) y = Switch(g, "air", y, engine.ClearAir, T.S("Enlever la fumée", "Remove the haze"), T.S("Enlève aussi les faisceaux des phares et des lampes. F3 en jeu pour comparer.", "Also removes headlight and lamp beams. F3 in game to compare."), delegate { engine.ClearAir = !engine.ClearAir; engine.TellAir(0); });
                if (y < 600) Para(g, T.S("Les réglages fins de l'image sont dans le jeu, avec F10. Changer de profil ou de ×2 ici les remplace.", "Fine picture settings are in game, with F10. Changing the profile or ×2 here replaces them."), 15, Ink.Faint, new RectangleF(In - 3, y + 18, Out - In, 44));
            }
            else if (part == "engine")
            {
                bool new90 = engine.In90, next = engine.InNext, lab = engine.InLab, sharp = !next && !lab && engine.Sharp && engine.HasTrial;
                if (engine.Has90) y = Choice(g, "e090", y, new90, T.S("0.9.0, le plus récent", "0.9.0, the latest"), T.S("Moins de coupures, routes plus nettes. S'il pose problème, reprends la 0.8.1 juste en dessous.", "Fewer stutters, sharper roads. If it causes trouble, go back to 0.8.1 just below."), delegate { engine.Trial90 = true; engine.Lab = false; });
                if (engine.HasNext) y = Choice(g, "e081", y, next && !new90, T.S("0.8.1, adapté à ta carte", "0.8.1, adapted to your card"), T.S("Le moteur d'avant, en secours.", "The previous engine, as a fallback."), delegate { engine.Next = true; engine.Trial90 = engine.Lab = false; });
                if (engine.HasTrial) y = Choice(g, "e075", y, sharp, T.S("0.7.5 avec netteté", "0.7.5 with sharpening"), T.S("Ton moteur d'avant, avec ses shaders déjà prêts.", "Your previous engine, with its shaders ready."), delegate { engine.Next = engine.Trial90 = engine.Lab = false; engine.Sharp = true; });
                if (!engine.Has90 || !engine.HasTrial || (!next && !lab && !sharp)) y = Choice(g, "eold", y, !next && !lab && !sharp, T.S("0.7.5 d'origine", "Original 0.7.5"), T.S("Sans netteté, en secours.", "Without sharpening, as a fallback."), delegate { engine.Next = engine.Trial90 = engine.Lab = engine.Sharp = false; });
                if (engine.HasLab && (lab || !engine.Has90)) y = Choice(g, "elab", y, lab, T.S("0.7.5 pour le test de la fumée", "0.7.5 for the haze test"), T.S("En jeu, dans la fumée, F3 essaie chaque effet en une minute. Remets la 0.8.1 après.", "In game, in the haze, F3 tries each effect in a minute. Go back to 0.8.1 after."), delegate { engine.Lab = true; engine.Next = engine.Trial90 = false; });
                y = Switch(g, "majauto", y, engine.AutoUpdate, T.S("Mises à jour de Cryonix", "Cryonix updates"), updater.CanUndo ? T.S("Cherche une nouvelle version au démarrage. Avant : ", "Looks for a new version at start. Before: ") + updater.UndoVersion : T.S("Cherche une nouvelle version au démarrage. Rien ne s'installe sans ton clic.", "Looks for a new version at start. Nothing installs without your click."), delegate { engine.AutoUpdate = !engine.AutoUpdate; });
                y = Switch(g, "quick", y, engine.Quick, T.S("Lancement rapide", "Quick start"), T.S("Prépare seulement les shaders déjà utilisés. Plus de saccades dans les endroits nouveaux.", "Only prepares shaders already used. More stutter in places you have not been."), delegate { engine.Quick = !engine.Quick; });
                Small(g, "prepare", T.S("Préparer les shaders", "Prepare shaders"), new RectangleF(In, y + 22, 196, 40), delegate { page = "play"; Start(true); });
                if (updateReady) Small(g, "update", T.S("Installer la nouvelle version", "Install the new version"), new RectangleF(In + 210, y + 22, 244, 40), delegate { page = "play"; Build(); });
                else Write(g, T.S("Évite les saccades des premières minutes, mais c'est long.", "Avoids stutter in the first minutes, but takes a while."), 15, false, Ink.Faint, In + 212, y + 33);
                if (engine.In90) Small(g, "bench", T.S("Mesurer le moteur", "Benchmark the engine"), new RectangleF(updater.CanUndo ? In + 274 : In, y + 74, 200, 40), Measure);
                if (updater.CanUndo) Small(g, "undo", T.S("Revenir à Cryonix ", "Back to Cryonix ") + updater.UndoVersion, new RectangleF(In, y + 74, 260, 40), UndoUpdate);
            }
            else if (part == "game")
            {
                string shown = engine.GameDir.Length == 0 ? T.S("Pas encore choisi", "Not chosen yet") : engine.GameDir;
                y = Row(g, "folder", y, T.S("Dossier du jeu", "Game folder"), Cut(g, shown, Ink.Font(15, false), 820), T.S("Changer", "Change"), ChooseFolder);
                string says = discordSays == "ok" ? T.S("Relié à Discord à ta dernière partie.", "Linked to Discord in your last game.") : discordSays.Length > 0 ? T.S("Discord a refusé : ", "Discord said no: ") + discordSays
                    : engine.DiscordId.Length == 0 ? T.S("Demande un numéro d'application, à copier une seule fois.", "Needs an application ID, copied only once.") : T.S("Tes amis voient que tu joues et depuis quand.", "Friends see that you play and since when.");
                y = Switch(g, "discord", y, engine.Discord, T.S("Afficher sur Discord", "Show on Discord"), says, FlipDiscord);
                if (engine.Discord) y = Switch(g, "mission", y, engine.DiscordMission, T.S("Montrer ma mission sur Discord", "Show my mission on Discord"), T.S("Le nom de ta dernière mission. Attention, ça peut spoiler tes amis.", "The name of your last mission. It may spoil your friends."), delegate { engine.DiscordMission = !engine.DiscordMission; });
                y = Switch(g, "ultimate", y, engine.Ultimate, "Ultimate Edition", T.S("À activer si tu l'as achetée sur ton compte Xbox.", "Turn on if you bought it on your Xbox account."), delegate { engine.Ultimate = !engine.Ultimate; });
                Switch(g, "vicepack", y, engine.VicePack, T.S("Pack Vintage Vice City", "Vintage Vice City Pack"), T.S("À activer si tu l'as acheté sur ton compte Xbox.", "Turn on if you bought it on your Xbox account."), delegate { engine.VicePack = !engine.VicePack; });
            }
            else if (part == "self")
            {
                y = Switch(g, "stay", y, engine.StayOpen, T.S("Garder Cryonix ouvert pendant le jeu", "Keep Cryonix open while playing"), T.S("Pratique sur ton deuxième écran, avec les FPS en direct.", "Handy on a second screen, with live FPS."), delegate { engine.StayOpen = !engine.StayOpen; });
                y = Switch(g, "anim", y, engine.Animate, "Animations", T.S("L'aurore, la neige et les transitions. Elles s'arrêtent pendant le jeu.", "Aurora, snow and transitions. They stop while you play."), delegate { engine.Animate = !engine.Animate; });
                y = Switch(g, "sounds", y, engine.Sounds, T.S("Sons", "Sounds"), T.S("En jeu, seuls la capture F2 et la fin des shaders font du bruit.", "In game, only F2 screenshots and the end of shaders make a sound."), delegate { engine.Sounds = Sound.On = !engine.Sounds; });
                Row(g, "shortcut", y, T.S("Raccourci sur le bureau", "Desktop shortcut"), T.S("Pour lancer Cryonix sans ouvrir son dossier.", "To start Cryonix without opening its folder."), T.S("Créer", "Create"), Shortcut);
            }
            else
            {
                string open = T.S("Ouvrir", "Open");
                y = Row(g, "copies", y, T.S("Copies des sauvegardes", "Save copies"), T.S("Une avant chaque partie, les dix dernières sont gardées.", "One before each game, the last ten are kept."), open, delegate { Open(engine.Copies); });
                y = Row(g, "shots", y, "Captures", T.S("Prises en jeu avec F2.", "Taken in game with F2."), open, delegate { Open(engine.Shots); });
                Row(g, "logs", y, T.S("Journaux", "Logs"), T.S("Ce que le moteur a noté à chaque partie.", "What the engine wrote down in each game."), open, delegate { Open(Path.GetDirectoryName(engine.Log)); });
            }
            if (notice != null) Write(g, Cut(g, notice, Ink.Font(16, true), Out - In), 16, true, Ink.Ember, In, 684);
        }

        float Chapter(Graphics g, string id, string text, float x)
        {
            bool on = part == id;
            float w = Wide(g, text, Ink.Font(18, true));
            Write(g, text, 18, true, on ? Ink.Text : Mix(Ink.Muted, Ink.Text, Over("c:" + id)), x, 106);
            if (on) using (var b = new SolidBrush(Ink.Ice)) g.FillRectangle(b, Go("line", x, .30f), 139, Go("linew", w, .30f), 3);
            var r = new RectangleF(x - 10, 96, w + 20, 44);
            Ring(g, "c:" + id, r);
            Put("c:" + id, r, delegate { if (part != id) Sound.Play("page"); part = id; notice = null; });
            return x + w + 32;
        }

        const float Tall = 72;
        /// Une ligne de reglage : le nom, ce que ca change, et de la place a droite pour la commande.
        void Label(Graphics g, string id, float y, float x, string name, string about)
        {
            float over = id.Length == 0 || Busy ? 0 : Over(id);
            if (over > 0) using (var b = new SolidBrush(Ink.Edge((int)(14 * over)))) g.FillRectangle(b, In - 14, y + 1, Out - In + 28, Tall - 1);
            Write(g, name, 18, true, Busy ? Ink.Muted : Ink.Text, x, y + 13);
            Write(g, about, 15, false, Ink.Muted, x, y + 38);
            Line(g, In, y + Tall, Out, 22);
        }

        float Switch(Graphics g, string id, float y, bool on, string name, string about, Action flip)
        {
            Label(g, id, y, In, name, about);
            var track = new RectangleF(Out - 54, y + 21, 54, 30);
            float slid = Go("s:" + id, on ? 1 : 0, .34f);
            using (GraphicsPath p = Ink.Round(track, 30))
            {
                Fill(g, p, Mix(Ink.Edge(30), Ink.Ice, slid));
                Stroke(g, p, Mix(Ink.Faint, Ink.Ice, slid), 1.3f);
            }
            using (var b = new SolidBrush(Mix(Ink.Muted, Ink.Deep, slid))) g.FillEllipse(b, track.X + 4 + 24 * slid, track.Y + 4, 22, 22);
            Ring(g, id, track);
            if (!Busy) Put(id, new RectangleF(In, y, Out - In, Tall), delegate { Change(flip); Sound.Play(notice != null ? "souci" : on ? "non" : "oui"); });
            return y + Tall;
        }

        float Choice(Graphics g, string id, float y, bool on, string name, string about, Action pick)
        {
            Label(g, id, y, In + 40, name, about);
            var c = new RectangleF(In + 2, y + 24, 24, 24);
            using (var p = new Pen(on ? Ink.Ice : Ink.Faint, on ? 2f : 1.4f)) g.DrawEllipse(p, c);
            float dot = 12 * Go("r:" + id, on ? 1 : 0, .34f);
            if (dot > .3f) using (var b = new SolidBrush(Ink.Ice)) g.FillEllipse(b, c.X + 12 - dot / 2, c.Y + 12 - dot / 2, dot, dot);
            Ring(g, id, c);
            if (!Busy) Put(id, new RectangleF(In, y, Out - In, Tall), delegate { Change(pick); if (!on) Sound.Play("oui"); });
            return y + Tall;
        }

        float Row(Graphics g, string id, float y, string name, string about, string button, Action click)
        {
            Label(g, "", y, In, name, about);
            float w = Wide(g, button, Ink.Font(16, true)) + 40;
            Small(g, id, button, new RectangleF(Out - w, y + 17, w, 38), click);
            return y + Tall;
        }

        void Change(Action what)
        {
            notice = null;
            what();
            string keep = notice;
            TrySave();
            if (keep != null) { notice = keep; RefreshStatus(); }
        }

        void Small(Graphics g, string id, string text, RectangleF r, Action click)
        {
            float over = Busy ? 0 : Over(id);
            using (GraphicsPath p = Ink.Round(r, 12))
            {
                Fill(g, p, Ink.Edge((int)(16 + 26 * over)));
                Stroke(g, p, Ink.Edge((int)(44 + 60 * over)), 1f);
            }
            Centre(g, text, Ink.Font(16, true), Busy ? Ink.Faint : Ink.Text, r);
            Ring(g, id, r);
            if (!Busy) Put(id, r, click);
        }

        // ---- page Credits

        void Credits(Graphics g)
        {
            Para(g, T.S(
                "Cryonix n'a pas écrit le moteur. Il repose sur le travail de ces projets libres :\n\n"
                + "Vodka 0.7.5, 0.8.1 et 0.9.0, par skuza et ses contributeurs : le moteur, et le style de l'interface.\n"
                + "AURA 1.0.3 et 1.1.6, par nogueiraaaabb : l'adaptation aux GTX 16.\n"
                + "Coroq 1.5.1 : l'ordre des lectures du jeu.\n"
                + "VIrage 0.7.3, par Enzo Fournet et ses contributeurs : la mesure du moteur, téléchargée à part.\n"
                + "PengVIn : l'idée du bilan du PC et du détail des sessions.\n"
                + "VIctory (Marvisak), larp (larpcity), Larp-Fall (Fall3D2), larp-more-better, VIctory-GTX1060-ES et tous ceux cités dans leurs README.\n"
                + "Sofia Sans, par Lettersoup : la police, sous licence SIL OFL 1.1.\n"
                + "Le décor et les sons ont été calculés pour Cryonix.\n\n"
                + "Licence GPL-3.0-or-later. Aucun fichier du jeu n'est fourni : il faut ta propre copie.\n"
                + "Projet indépendant, sans lien avec l'éditeur du jeu.",
                "Cryonix did not write the engine. It stands on these free projects:\n\n"
                + "Vodka 0.7.5, 0.8.1 and 0.9.0, by skuza and contributors: the engine, and the look of the interface.\n"
                + "AURA 1.0.3 and 1.1.6, by nogueiraaaabb: the GTX 16 adaptation.\n"
                + "Coroq 1.5.1: the order of the game's reads.\n"
                + "VIrage 0.7.3, by Enzo Fournet and contributors: the engine benchmark, downloaded separately.\n"
                + "PengVIn: the idea of the PC check and session details.\n"
                + "VIctory (Marvisak), larp (larpcity), Larp-Fall (Fall3D2), larp-more-better, VIctory-GTX1060-ES and everyone named in their READMEs.\n"
                + "Sofia Sans, by Lettersoup: the typeface, under the SIL OFL 1.1.\n"
                + "The scenery and sounds were computed for Cryonix.\n\n"
                + "GPL-3.0-or-later. No game files are included: you need your own copy.\n"
                + "Independent project, not affiliated with the game's publisher."), 18, Ink.Text, new RectangleF(In - 3, 168, Out - In, 460));
            Write(g, "Cryonix " + Engine.Version, 15, false, Ink.Faint, In, 684);
        }
    }
}
