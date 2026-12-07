using System.Drawing;

namespace GlobalToneFX;

/// <summary>
/// 配色照网易云音乐来的：暖咖啡色底 + 哑光香槟金，不是「纯黑 + 亮黄」。
/// 纯黑会显得又硬又脏，暖棕反而柔和，金色也得压低饱和度才对味。
/// </summary>
public static class Theme
{
    public static readonly Color BgTop    = Color.FromArgb(58, 47, 39);    // 渐变顶：暖棕
    public static readonly Color BgBottom = Color.FromArgb(31, 25, 21);    // 渐变底：深咖
    public static readonly Color Bg        = Color.FromArgb(42, 34, 29);   // 兜底底色
    public static readonly Color Card      = Color.FromArgb(66, 54, 45);   // 次级按钮 / 输入框
    public static readonly Color CardHover = Color.FromArgb(82, 67, 56);
    public static readonly Color Track     = Color.FromArgb(86, 71, 58);   // 滑杆槽
    public static readonly Color Gold      = Color.FromArgb(230, 190, 125); // 香槟金
    public static readonly Color GoldDeep  = Color.FromArgb(184, 142, 84);  // 暗金
    public static readonly Color Text      = Color.FromArgb(243, 234, 223);
    public static readonly Color Dim       = Color.FromArgb(176, 158, 140);

    public static readonly Color Ok   = Color.FromArgb(150, 196, 140);
    public static readonly Color Warn = Color.FromArgb(224, 172, 108);
    public static readonly Color Bad  = Color.FromArgb(224, 138, 120);
}
