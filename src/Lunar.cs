using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace DeskMemo
{
    /// <summary>
    /// 预生成的农历显示数据（1900-01-01 ~ 2100-12-31，与 lunar-javascript 输出一致）。
    /// 数据来源：scripts/gen_lunar_data.js 在构建前生成 src/LunarData.bin（gzip）。
    /// </summary>
    public static class Lunar
    {
        private static readonly DateTime Start = new DateTime(1900, 1, 1);
        private static string[] texts = new string[0];
        private static string[] ganzhis = new string[0];
        private static ushort[] dayText = new ushort[0];
        private static ushort[] dayGz = new ushort[0];
        private static bool loaded;

        private static void Ensure()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                string resName = null;
                foreach (var n in asm.GetManifestResourceNames())
                {
                    if (n.EndsWith("LunarData.bin", StringComparison.OrdinalIgnoreCase)) { resName = n; break; }
                }
                if (resName == null) return;
                using (var s = asm.GetManifestResourceStream(resName))
                using (var gz = new GZipStream(s, CompressionMode.Decompress))
                using (var br = new BinaryReader(gz, Encoding.UTF8))
                {
                    int count = br.ReadInt32();
                    texts = ReadStrings(br);
                    ganzhis = ReadStrings(br);
                    dayText = new ushort[count];
                    for (int i = 0; i < count; i++) dayText[i] = br.ReadUInt16();
                    dayGz = new ushort[count];
                    for (int i = 0; i < count; i++) dayGz[i] = br.ReadUInt16();
                }
            }
            catch
            {
                texts = new string[0];
                ganzhis = new string[0];
                dayText = new ushort[0];
                dayGz = new ushort[0];
            }
        }

        private static string[] ReadStrings(BinaryReader br)
        {
            int n = br.ReadInt32();
            var arr = new string[n];
            for (int i = 0; i < n; i++)
            {
                int len = br.ReadInt32();
                var bytes = br.ReadBytes(len);
                arr[i] = Encoding.UTF8.GetString(bytes);
            }
            return arr;
        }

        private static int IndexOf(DateTime d)
        {
            int idx = (d.Date - Start).Days;
            return (idx >= 0 && idx < dayText.Length) ? idx : -1;
        }

        public static string Text(DateTime d)
        {
            Ensure();
            int idx = IndexOf(d);
            return idx >= 0 ? texts[dayText[idx]] : "";
        }

        public static string Ganzhi(DateTime d)
        {
            Ensure();
            int idx = IndexOf(d);
            return idx >= 0 ? ganzhis[dayGz[idx]] : "";
        }
    }
}
