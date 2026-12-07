using System.Text.RegularExpressions;

namespace WarTable
{
    /// <summary>
    /// 键盘提示过滤：头显（XR）里没有键盘，界面上的 [H] [E] [Z] [Tab] [K] 之类按键提示一律抹掉；桌面端保留。
    /// WarGame 每帧写入 Hidden（XR 激活 = true）。
    /// </summary>
    public static class KeyHint
    {
        /// <summary>XR 激活时为 true：此时 Strip 会移除所有键盘提示。</summary>
        public static bool Hidden;

        // 跳过教学的提示整段去掉；“按 [E]”整体去掉；单独的 [X] / [Z/X/B/M] / [1-4/0] / [Tab] / [空格] 去掉
        static readonly Regex SkipRx = new(@"\s*[·\|]?\s*\[K\][^\s·\|<\n]*", RegexOptions.Compiled);
        static readonly Regex PressRx = new(@"(?:或\s*)?按\s*\[(?:[A-Za-z]|Tab|Esc|Space|空格|\d(?:-\d)?(?:/\d)?|[A-Za-z](?:/[A-Za-z])+)\]\s*", RegexOptions.Compiled);
        static readonly Regex KeyRx = new(@"\s*\[(?:[A-Za-z]|Tab|Esc|Space|空格|\d(?:-\d)?(?:/\d)?|[A-Za-z](?:/[A-Za-z])+)\]", RegexOptions.Compiled);

        /// <summary>XR 下去掉按键提示；桌面端原样返回。</summary>
        public static string Strip(string s)
        {
            if (!Hidden || string.IsNullOrEmpty(s) || s.IndexOf('[') < 0) return s;
            s = SkipRx.Replace(s, "");
            s = PressRx.Replace(s, "");
            s = KeyRx.Replace(s, "");
            return s;
        }
    }
}
