using System.Text.RegularExpressions;

namespace AccLapTimer.Core;

/// <summary>
/// 휴대폰·태블릿 대시보드의 화면 구성. 칸마다 보일 항목의 이름을 담는다.
/// 고를 수 있는 항목과 그 모양은 Dash/index.html의 ITEMS와 PANELS에 있다.
/// </summary>
public sealed partial class DashLayout
{
    /// <summary>맨 아래 줄 8칸 (주행 탭과 트랙 탭).</summary>
    public string[] Cells { get; set; } = [.. DefaultCells];
    /// <summary>주행 탭의 왼쪽 · 가운데 · 오른쪽.</summary>
    public string[] Panels { get; set; } = [.. DefaultPanels];
    /// <summary>"숫자 4개" 패널에 보일 항목: 왼쪽 자리 4개, 가운데 4개, 오른쪽 4개.</summary>
    public string[] Nums { get; set; } = [.. DefaultNums];
    /// <summary>쓸어 넘겨 볼 탭.</summary>
    public string[] Pages { get; set; } = [.. AllPages];

    public static readonly string[] DefaultCells = ["tc", "tcc", "abs", "bb", "map", "fuel", "fuellap", "fuelleft"];
    public static readonly string[] DefaultPanels = ["tyres", "gear", "timing"];
    public static readonly string[] DefaultNums = ["delta", "best", "last", "est", "delta", "best", "last", "est", "delta", "best", "last", "est"];
    public static readonly string[] AllPages = ["drive", "track", "timing", "race"];

    /// <summary>칸 수를 맞추고, 빠졌거나 이상한 값은 처음 구성으로 채운다. 탭은 하나 이상 남긴다.</summary>
    public DashLayout Clean()
    {
        static string[] Fit(string[]? a, string[] def) => [.. def.Select((d, i) => a != null && i < a.Length && a[i] is { } v && Id().IsMatch(v) ? v : d)];
        var pages = AllPages.Where(p => Pages?.Contains(p) == true).ToArray();
        return new() { Cells = Fit(Cells, DefaultCells), Panels = Fit(Panels, DefaultPanels), Nums = Fit(Nums, DefaultNums), Pages = pages.Length > 0 ? pages : [.. AllPages] };
    }

    [GeneratedRegex(@"\A[a-z0-9]{1,12}\z")]
    private static partial Regex Id();
}
