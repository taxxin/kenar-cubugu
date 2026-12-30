using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace KenarCubugu
{
    public enum Edge { Sol, Sag, Ust, Alt }
    public enum Align { Bas, Orta, Son }
    public enum DesktopAction { Sor, Kaldir, Birak }

    public class Item
    {
        public string Name;
        /// Kisayollarda depodaki dosya adi, digerlerinde tam yol.
        public string Path;
        public bool Stored;
    }

    public class Settings
    {
        public Edge Edge = Edge.Sag;
        public Align Align = Align.Orta;
        public string Monitor = "";      // bos = tum ekranlar
        public int IconSize = 40;
        public bool ShowNames = true;
        public bool ShowHint = true;
        public bool WholeEdge = true;
        public bool OnlyOnDesktop = true; // ekranda acik program varken cubuk gelmez
        public DesktopAction OnDesktop = DesktopAction.Sor;
        public List<Item> Items = new List<Item>();
    }

    public class Store
    {
        public readonly string Root, LinkDir;
        readonly string file;
        public Settings S;

        public Store(string root)
        {
            Root = root;
            LinkDir = Path.Combine(root, "Kisayollar");
            file = Path.Combine(root, "ayarlar.xml");
            Directory.CreateDirectory(LinkDir);
            Load();
        }

        void Load()
        {
            if (File.Exists(file))
            {
                try
                {
                    using (var r = File.OpenRead(file)) S = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(r);
                    return;
                }
                catch { try { File.Copy(file, file + ".bozuk", true); } catch { } }
            }
            // Ayar dosyasi yok ya da bozuk: depodaki kisayollardan listeyi yeniden kur.
            S = new Settings();
            foreach (var f in Directory.GetFiles(LinkDir))
                S.Items.Add(new Item { Name = Path.GetFileNameWithoutExtension(f), Path = Path.GetFileName(f), Stored = true });
        }

        public void Save()
        {
            string tmp = file + ".tmp";
            using (var w = File.Create(tmp)) new XmlSerializer(typeof(Settings)).Serialize(w, S);
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }

        public string FullPath(Item i) => i.Stored ? Path.Combine(LinkDir, i.Path) : i.Path;

        public static bool IsLink(string p)
        {
            string e = Path.GetExtension(p).ToLowerInvariant();
            return e == ".lnk" || e == ".url" || e == ".appref-ms";
        }

        public string NewLinkPath(string name, string ext)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim();
            if (name == "") name = "Kısayol";
            if (name.Length > 80) name = name.Substring(0, 80);
            string p = Path.Combine(LinkDir, name + ext);
            for (int n = 2; File.Exists(p); n++) p = Path.Combine(LinkDir, name + " (" + n + ")" + ext);
            return p;
        }

        /// Dosyayi cubuga ekler. Kisayollar kopyalanir; program/klasor/belge yerinde kalir, yalniz yolu tutulur.
        /// Zaten ekliyse false doner.
        public bool Add(string src, ref int index)
        {
            Item it;
            if (IsLink(src) && File.Exists(src))
            {
                byte[] bytes = File.ReadAllBytes(src);
                string ext = Path.GetExtension(src);
                if (S.Items.Any(x => x.Stored && SameBytes(FullPath(x), bytes))) return false;
                string dst = NewLinkPath(Path.GetFileNameWithoutExtension(src), ext);
                File.WriteAllBytes(dst, bytes);
                it = new Item { Name = Path.GetFileNameWithoutExtension(src), Path = Path.GetFileName(dst), Stored = true };
            }
            else
            {
                if (S.Items.Any(x => !x.Stored && string.Equals(x.Path, src, StringComparison.OrdinalIgnoreCase))) return false;
                string name = Directory.Exists(src) ? Path.GetFileName(src.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(src);
                it = new Item { Name = string.IsNullOrEmpty(name) ? src : name, Path = src };
            }
            Insert(it, ref index);
            return true;
        }

        public void AddStored(string fullPath, string name, ref int index) =>
            Insert(new Item { Name = name, Path = Path.GetFileName(fullPath), Stored = true }, ref index);

        void Insert(Item it, ref int index)
        {
            index = Math.Max(0, Math.Min(index, S.Items.Count));
            S.Items.Insert(index++, it);
        }

        static bool SameBytes(string path, byte[] b)
        {
            try { return new FileInfo(path).Length == b.Length && File.ReadAllBytes(path).SequenceEqual(b); }
            catch { return false; }
        }
    }
}
