using System;
using System.IO;
using System.Text;

namespace AfStateBridge
{
    /// <summary>
    /// 日志：写在本 Mod 目录下的 AfStateBridge.log，超 2MB 自动轮转。
    /// </summary>
    internal static class BridgeLog
    {
        private static readonly object Lock = new object();
        private static string _path;
        private const long MaxBytes = 2L * 1024L * 1024L;

        internal static void Write(string msg)
        {
            try
            {
                lock (Lock)
                {
                    if (_path == null) _path = ResolvePath();
                    Rotate();
                    File.AppendAllText(_path,
                        "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + msg + Environment.NewLine,
                        Encoding.UTF8);
                }
            }
            catch { }
        }

        private static string ResolvePath()
        {
            try
            {
                string loc = typeof(BridgeLog).Assembly.Location;
                if (!string.IsNullOrEmpty(loc))
                {
                    // bin\Win64_Shipping_Client\AfStateBridge.dll → 上三级 = 模块根
                    string modRoot = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(loc)));
                    if (!string.IsNullOrEmpty(modRoot))
                        return Path.Combine(modRoot, "AfStateBridge.log");
                }
            }
            catch { }
            try { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AfStateBridge.log"); }
            catch { return "AfStateBridge.log"; }
        }

        private static void Rotate()
        {
            try
            {
                if (!File.Exists(_path) || new FileInfo(_path).Length < MaxBytes) return;
                string old = _path + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(_path, old);
            }
            catch { }
        }
    }
}
