using System.Text.RegularExpressions;

namespace AccLapTimer.Core;

/// <summary>자동 업데이트로 받아 둔 설치 파일의 이름.</summary>
public static class UpdateFiles
{
    private static readonly Regex Pattern = new(@"^AccLapTimer_(\d+\.\d+\.\d+)_x64-setup\.exe\z");

    /// <summary>설치 파일 이름이면 그 버전, 아니면 null.</summary>
    public static Version? VersionOf(string name) =>
        Pattern.Match(name) is { Success: true } m && Version.TryParse(m.Groups[1].Value, out var v) ? v : null;

    /// <summary>이미 설치해서 더 쓸 일이 없는 파일들: 지금 버전이거나 더 옛 버전. 이름이 다른 파일은 고르지 않는다.</summary>
    public static IEnumerable<string> Old(IEnumerable<string> paths, Version current) =>
        paths.Where(p => VersionOf(Path.GetFileName(p)) is { } v && v <= current);
}
