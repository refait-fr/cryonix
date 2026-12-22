// Mises a jour de Cryonix par GitHub, signees : la cle privee reste sur le PC de Rida,
// Cryonix ne garde que la cle publique et refuse tout fichier qui ne correspond pas.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Cryonix
{
    class Manifest
    {
        public class Item { public string Name, Sha, From = ""; public long Size; public bool Extra; }

        public string Version = "", Notes = "";
        public bool Shaders;
        public List<Item> Files = new List<Item>();

        /// Seuls ces fichiers peuvent venir d'une mise a jour, et seulement a cote de Cryonix.
        public static readonly string[] Allowed = { "Cryonix.exe", "vodka-081.exe", "vodka-stable.exe" };

        /// Les fichiers ajoutes depuis la 2.7.1. Leur ligne commence par "plus" : un Cryonix plus ancien la saute
        /// au lieu de refuser toute la mise a jour, puis le nouveau vient chercher ce qui lui manque.
        public static readonly string[] Extras = { "vodka-090.exe" };

        public static bool Known(string name) { return Array.IndexOf(Allowed, name) >= 0 || Array.IndexOf(Extras, name) >= 0; }

        public static Manifest Parse(string text)
        {
            var m = new Manifest();
            foreach (string raw in text.Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int sp = line.IndexOf(' ');
                string key = sp < 0 ? line : line.Substring(0, sp), rest = sp < 0 ? "" : line.Substring(sp + 1).Trim();
                if (key == "version") m.Version = rest;
                else if (key == "shaders") m.Shaders = rest == "oui";
                else if (key == "notes") m.Notes = rest;
                else if (key == "file" || key == "plus")
                {
                    string[] p = rest.Split(' ');
                    // name sha taille [version ou il est publie, si plus ancienne]
                    if (p.Length < 3 || p.Length > 4 || Array.IndexOf(key == "plus" ? Extras : Allowed, p[0]) < 0 || p[1].Length != 64) throw new InvalidDataException("ligne refusee : " + line);
                    if (p.Length == 4 && !System.Text.RegularExpressions.Regex.IsMatch(p[3], @"^\d+\.\d+\.\d+$")) throw new InvalidDataException("ligne refusee : " + line);
                    m.Files.Add(new Item { Name = p[0], Sha = p[1].ToLowerInvariant(), Size = long.Parse(p[2]), From = p.Length == 4 ? p[3] : "", Extra = key == "plus" });
                }
            }
            if (!System.Text.RegularExpressions.Regex.IsMatch(m.Version, @"^\d+\.\d+\.\d+$")) throw new InvalidDataException("version illisible");
            foreach (Item f in m.Files) if (f.From.Length == 0) f.From = m.Version;
            return m;
        }

        public string Text()
        {
            var b = new StringBuilder();
            b.Append("version ").Append(Version).Append("\n");
            b.Append("shaders ").Append(Shaders ? "oui" : "non").Append("\n");
            if (Notes.Length > 0) b.Append("notes ").Append(Notes.Replace("\r", " ").Replace("\n", " ")).Append("\n");
            foreach (Item f in Files)
            {
                b.Append(f.Extra ? "plus " : "file ").Append(f.Name).Append(' ').Append(f.Sha).Append(' ').Append(f.Size);
                if (f.From.Length > 0 && f.From != Version) b.Append(' ').Append(f.From);
                b.Append("\n");
            }
            return b.ToString();
        }
    }

    class Updater
    {
        public const string Repo = "refait-fr/cryonix";
        /// La cle publique de Rida (cle-mises-a-jour\publique.xml, creee le 22/12/2026).
        public const string PublicKey = "<RSAKeyValue><Modulus>wJyuanlICC6lXWvMGUBUQVCddO6dZL1Lx053H/blaxVEQMvbFjsmVzt4YT51K/TTv+UW5BRBeeujzLcnrOU2BxQo2yWLUdVQArlnVsdQgPLWD7DZmbU2/2af2/x+alzWBr4HiS0T1aDSux7jS37m+MSF5XbL6tTmnfucBENGO1+oRPlvWxkJp9JmV1dCrfYssjnkQfiqyYs52aKr39cM0UOtIfxIg+yj65KvrxFfCaH6GfqgHf6fi38yo/ET960Jfd6P16+zLRhqYfsZFyvlsxqsHXq4ZYkul8pP4bCx/uwcwesol/mQ7vlOOHIp3WXLFKNZWRH62CMURiQGne+NixoePOb6AH5ceU76tJ6xx5aiS5csuR26NFs+T0scEWJzOxIqR2k44NKMViUTW1jpCSgZEXb0HFNFjA2mKKHXlSkzSMQiDXulO41mjGN4u1rzPzglWXmj873zwVzfggcme8Xo/i2667/B6j3PUblE+I8vkLrPhY/KsonIjiqt+a79</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

        public string Base = "https://github.com/" + Repo + "/releases";
        public string Key = PublicKey;
        public string Mine = Engine.Version;
        readonly string root, self;

        /// La version trouvee en ligne, plus recente et bien signee, ou null.
        public Manifest Found;

        public Updater(string root, string self) { this.root = root; this.self = self; }

        string Back { get { return Path.Combine(root, "maj", "avant"); } }
        public bool CanUndo { get { return File.Exists(Path.Combine(Back, "version.txt")); } }
        public string UndoVersion { get { try { return File.ReadAllText(Path.Combine(Back, "version.txt")).Trim(); } catch (Exception) { return ""; } } }

        static Updater()
        {
            // GitHub n'accepte que TLS 1.2 et plus ; le .NET 4.6.2 de base ne le propose pas toujours.
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { }
        }

        byte[] Get(string url, int timeoutMs)
        {
            var req = WebRequest.Create(url);
            req.Timeout = timeoutMs;
            var http = req as HttpWebRequest;
            if (http != null) { http.UserAgent = "Cryonix/" + Mine; http.AllowAutoRedirect = true; http.ReadWriteTimeout = timeoutMs; }
            using (var resp = req.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var mem = new MemoryStream())
            {
                s.CopyTo(mem);
                return mem.ToArray();
            }
        }

        public static bool Verify(byte[] data, string signatureBase64, string keyXml)
        {
            try
            {
                using (var rsa = new RSACryptoServiceProvider(new CspParameters(24)))
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(keyXml);
                    return rsa.VerifyData(data, Convert.FromBase64String(signatureBase64.Trim()), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
            }
            catch (Exception) { return false; }
        }

        public static string Sign(byte[] data, string privateXml)
        {
            using (var rsa = new RSACryptoServiceProvider(new CspParameters(24)))
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(privateXml);
                return Convert.ToBase64String(rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
            }
        }

        public static string Sha(string file)
        {
            using (var h = SHA256.Create())
            using (var s = File.OpenRead(file))
                return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        public static int Compare(string a, string b)
        {
            string[] x = a.Split('.'), y = b.Split('.');
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                int p = i < x.Length ? int.Parse(x[i]) : 0, q = i < y.Length ? int.Parse(y[i]) : 0;
                if (p != q) return p < q ? -1 : 1;
            }
            return 0;
        }

        /// Regarde en ligne. Sans reseau, avec une signature fausse ou une version pas plus recente : rien.
        public bool Check()
        {
            Found = null;
            try
            {
                byte[] text = Get(Base + "/latest/download/manifest.txt", 8000);
                string sig = Encoding.ASCII.GetString(Get(Base + "/latest/download/manifest.sig", 8000));
                if (!Verify(text, sig, Key)) { Log("signature refusee : rien n'est propose"); return false; }
                Manifest m = Manifest.Parse(Encoding.UTF8.GetString(text));
                int newer = Compare(m.Version, Mine);
                if (newer < 0) return false;
                // Deja a jour : seulement un moteur que l'ancien Cryonix ne savait pas telecharger.
                if (newer == 0) m.Files.RemoveAll(delegate(Manifest.Item f) { return !f.Extra || File.Exists(Target(f.Name)); });
                if (m.Files.Count == 0) return false;
                Found = m;
                return true;
            }
            catch (Exception x) { Log("pas de verification : " + x.Message); return false; }
        }

        string Target(string name) { return name == "Cryonix.exe" ? self : Path.Combine(root, name); }

        /// Telecharge, verifie chaque fichier, puis remplace. L'ancienne version va dans maj\avant.
        /// Rend null si tout va bien, sinon le probleme. Rien n'est remplace tant qu'un fichier est faux.
        public string Install()
        {
            Manifest m = Found;
            if (m == null) return "aucune mise a jour";
            string dir = Path.Combine(root, "maj", m.Version);
            try
            {
                Directory.CreateDirectory(dir);
                var ready = new List<Manifest.Item>();
                foreach (Manifest.Item f in m.Files)
                {
                    string have = Target(f.Name);
                    if (File.Exists(have) && new FileInfo(have).Length == f.Size && Sha(have) == f.Sha) continue;
                    string got = Path.Combine(dir, f.Name);
                    if (!(File.Exists(got) && Sha(got) == f.Sha))
                    {
                        byte[] data = Get(Base + "/download/v" + f.From + "/" + f.Name, 300000);
                        File.WriteAllBytes(got + ".part", data);
                        if (data.Length != f.Size || Sha(got + ".part") != f.Sha) { File.Delete(got + ".part"); return f.Name + " ne correspond pas a la signature. Rien n'a ete change."; }
                        if (File.Exists(got)) File.Delete(got);
                        File.Move(got + ".part", got);
                    }
                    ready.Add(f);
                }
                if (ready.Count == 0) return null;
                // Un moteur ajoute a la meme version ne remplace rien : le retour a la version d'avant reste possible.
                if (m.Version == Mine) foreach (Manifest.Item f in ready) File.Copy(Path.Combine(dir, f.Name), Target(f.Name));
                else Swap(ready, dir, m.Version);
                Log("installe " + m.Version + " (" + ready.Count + " fichier(s))");
                return null;
            }
            catch (Exception x) { Log("echec : " + x); return x.Message; }
        }

        /// Garde l'actuel dans maj\avant, puis pose le nouveau. Cryonix.exe peut etre renomme meme ouvert.
        void Swap(List<Manifest.Item> files, string from, string version)
        {
            if (Directory.Exists(Back)) Directory.Delete(Back, true);
            Directory.CreateDirectory(Back);
            foreach (Manifest.Item f in files)
            {
                string place = Target(f.Name);
                if (File.Exists(place)) File.Move(place, Path.Combine(Back, f.Name));
                File.Copy(Path.Combine(from, f.Name), place);
            }
            File.WriteAllText(Path.Combine(Back, "version.txt"), Mine);
        }

        /// Remet la version d'avant ; celle qu'on quitte prend sa place dans maj\avant.
        public string Undo()
        {
            if (!CanUndo) return "pas de version d'avant";
            try
            {
                string was = UndoVersion, swap = Path.Combine(root, "maj", "retour");
                if (Directory.Exists(swap)) Directory.Delete(swap, true);
                Directory.CreateDirectory(swap);
                foreach (string file in Directory.GetFiles(Back))
                {
                    string name = Path.GetFileName(file);
                    if (!Manifest.Known(name)) continue;
                    string place = Target(name);
                    if (File.Exists(place)) File.Move(place, Path.Combine(swap, name));
                    File.Move(file, place);
                }
                File.WriteAllText(Path.Combine(swap, "version.txt"), Mine);
                Directory.Delete(Back, true);
                Directory.Move(swap, Back);
                Log("retour a " + was);
                return null;
            }
            catch (Exception x) { Log("retour impossible : " + x); return x.Message; }
        }

        void Log(string what)
        {
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "logs"));
                File.AppendAllText(Path.Combine(root, "logs", "mises-a-jour.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + what + "\r\n");
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------ cote Rida : publier

        /// Prepare une version a publier : manifeste signe et fichiers dans out\v<version>.
        /// Le moteur n'est joint que s'il a change depuis la derniere publication (derniere.txt).
        public static string Publish(string root, string self, string keyFile, string outDir, string notes, string version = null)
        {
            string keyDir = Path.GetDirectoryName(keyFile), last = Path.Combine(keyDir, "derniere.txt");
            var before = new Dictionary<string, Manifest.Item>();
            // Sur GitHub, le manifeste precedent vient du reseau : il est verifie avant de servir.
            string lastSig = Path.Combine(keyDir, "derniere.sig");
            if (File.Exists(lastSig) && !Verify(File.ReadAllBytes(last), File.ReadAllText(lastSig), File.ReadAllText(keyFile))) throw new InvalidDataException("le manifeste precedent est mal signe");
            if (File.Exists(last))
                foreach (Manifest.Item f in Manifest.Parse(File.ReadAllText(last)).Files) before[f.Name] = f;
            var m = new Manifest { Version = version ?? Engine.Version, Notes = notes ?? "" };
            string dir = Path.Combine(outDir, "v" + m.Version);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            var all = new List<string>(Manifest.Allowed);
            all.AddRange(Manifest.Extras);
            foreach (string name in all)
            {
                string file = name == "Cryonix.exe" ? self : Path.Combine(root, name);
                Manifest.Item old;
                // Moteur absent (publication depuis GitHub) : on garde celui deja publie.
                if (!File.Exists(file)) { if (before.TryGetValue(name, out old)) m.Files.Add(old); continue; }
                var item = new Manifest.Item { Name = name, Sha = Sha(file), Size = new FileInfo(file).Length, From = m.Version, Extra = Array.IndexOf(Manifest.Extras, name) >= 0 };
                // Un moteur deja publie et inchange n'est pas renvoye : on pointe vers la version qui l'a.
                if (name != "Cryonix.exe" && before.TryGetValue(name, out old) && old.Sha == item.Sha && Compare(old.From, m.Version) < 0) item.From = old.From;
                else
                {
                    File.Copy(file, Path.Combine(dir, name));
                    if (name == "vodka-081.exe" || name == "vodka-090.exe") m.Shaders = true;
                }
                m.Files.Add(item);
            }
            byte[] text = Encoding.UTF8.GetBytes(m.Text());
            File.WriteAllBytes(Path.Combine(dir, "manifest.txt"), text);
            File.WriteAllText(Path.Combine(dir, "manifest.sig"), Sign(text, File.ReadAllText(keyFile)));
            // Le script la copie a cote de la cle une fois la version en ligne : un essai rate ne compte pas.
            File.WriteAllBytes(Path.Combine(outDir, "derniere.txt"), text);
            File.WriteAllText(Path.Combine(outDir, "version.txt"), m.Version);
            return dir;
        }
    }
}
