using System.Reflection;
using System.Text.Json.Serialization;

namespace NekoOrganize.Core.Tests;

/// <summary>설정을 다루는 시험이 함께 쓰는 도우미.</summary>
internal static class SettingsTestHelpers
{
    /// <summary>settings.json에 저장되는 속성 — public으로 읽고 쓰는 인스턴스 속성 전부. 계산 속성([JsonIgnore])은 빠진다.</summary>
    public static IReadOnlyList<PropertyInfo> PersistedProperties { get; } = typeof(AppSettings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.GetMethod?.IsPublic == true && p.SetMethod?.IsPublic == true
                    && p.GetIndexParameters().Length == 0
                    && p.GetCustomAttribute<JsonIgnoreAttribute>() == null)
        .ToArray();

    /// <summary>값이 서로 다른 저장 속성을 "이름: a ≠ b" 꼴로 모은다 — 전부 같으면 빈 목록. except에 적은 이름은 건너뛴다.</summary>
    public static List<string> Differences(AppSettings a, AppSettings b, params string[] except) =>
        PersistedProperties
            .Where(p => !except.Contains(p.Name) && !Equals(p.GetValue(a), p.GetValue(b)))
            .Select(p => $"{p.Name}: {p.GetValue(a) ?? "(null)"} ≠ {p.GetValue(b) ?? "(null)"}")
            .ToList();

    /// <summary>선택지·형식이 정해진 속성에 넣을, 기본값이 아닌 유효한 값.
    /// Load의 이관 규칙이 유효값 밖의 값을 기본값으로 되돌리므로, 아무 글이나 넣으면 저장→읽기에서 살아남지 못한다.</summary>
    private static readonly Dictionary<string, string> ValidAlternates = new()
    {
        [nameof(AppSettings.Theme)] = "Dark",
        [nameof(AppSettings.UiLanguage)] = "ja",
        [nameof(AppSettings.LibraryFolders)] = "Uncensored|D:\\만화 テスト\nRaw|E:\\원본",   // 읽을 때 "분류코드|경로" 줄만 남는다
    };

    /// <summary>모든 저장 속성이 기본값과 다른 설정. 값은 Load의 이관 규칙(유효값·범위)을 통과하는 것만 쓴다.
    /// 새 속성에 선택지나 범위 제한을 걸었다면 여기에도 유효한 값을 만드는 규칙을 더한다.</summary>
    public static AppSettings NonDefaultSettings()
    {
        var s = new AppSettings();
        foreach (var p in PersistedProperties)
        {
            object next = p.GetValue(s) switch
            {
                bool b => !b,
                int i => i + 1,
                long l => l + 1,
                double d => d * 0.75 + 0.001,
                string => ValidAlternates.TryGetValue(p.Name, out var alt) ? alt : $"{p.Name} 값 テスト",
                _ => throw new NotSupportedException($"{p.Name}: {p.PropertyType.Name} 형식의 설정에 넣을 값을 만드는 규칙이 없어요."),
            };
            p.SetValue(s, next);
        }
        return s;
    }

    /// <summary>환경변수를 잠시 바꿔(null이면 지운다) body를 돌리고 원래 값으로 되돌린다.
    /// 환경변수는 프로세스 전체가 같이 쓰므로 이것을 부르는 시험은 [Collection(EnvCollection.Name)]에 둔다.</summary>
    public static T WithEnv<T>(string name, string? value, Func<T> body)
    {
        var before = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
        try { return body(); }
        finally { Environment.SetEnvironmentVariable(name, before); }
    }

    public static void WithEnv(string name, string? value, Action body) =>
        WithEnv(name, value, () => { body(); return 0; });
}
