using System;
using System.IO;

namespace SkylinesAgentBridge
{
    // 地図データの置き場所。環境変数 NAGOYA_DATA_ROOT で指定する。
    internal static class DataPath
    {
        private static readonly string Root = Environment.GetEnvironmentVariable("NAGOYA_DATA_ROOT") ?? @"C:\NagoyaData";
        internal static string At(string relative) { return relative.Length == 0 ? Root : Path.Combine(Root, relative); }
    }
}
