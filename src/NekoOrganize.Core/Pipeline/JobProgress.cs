namespace NekoOrganize.Core.Pipeline;

/// <summary>작업의 단계 (차례대로)</summary>
public enum JobPhase
{
    /// <summary>훑기: 작품 찾기</summary>
    Scan,
    /// <summary>지문: 쪽 그림 읽기</summary>
    Fingerprint,
    /// <summary>맞대기: 같은 그림을 가진 작품 쌍 찾기</summary>
    Match,
    /// <summary>고르기: 남길 것·치울 것</summary>
    Plan,
    /// <summary>정리: 보관 폴더로 옮기기</summary>
    Apply,
}

/// <summary>작업의 진행 보고</summary>
/// <param name="Phase">단계 (화면은 글이 아니라 이 값으로 가름)</param>
/// <param name="Stage">지금 하는 일 (화면 언어로)</param>
/// <param name="Percent">진행률 0~100 (찾기는 네 단계를 통틀어, 정리는 정리만)</param>
/// <param name="Item">정리에서 방금 끝난 작품 폴더의 전체 경로 (메인 창이 줄을 찾는 열쇠). 찾기에서는 null</param>
/// <param name="Done">Item이 끝났는지</param>
/// <param name="Error">Item이 실패한 까닭 (옮기지 못함)</param>
/// <param name="Warning">Item은 됐지만 알릴 것 (옮겼는데 기록을 못 씀)</param>
/// <param name="MovedTo">Item을 옮긴 자리 (보관 폴더 안). 못 옮겼으면 null</param>
public record JobProgress(JobPhase Phase, string Stage, double Percent, string? Item = null, bool Done = false, string? Error = null, string? Warning = null, string? MovedTo = null);

/// <summary>정리의 결과</summary>
/// <param name="Moved">옮긴 작품 수</param>
/// <param name="Failed">옮기지 못한 작품 수</param>
/// <param name="RunDirs">이번에 쓴 보관 폴더들 (라이브러리 폴더마다 하나)</param>
public sealed record ApplyResult(int Moved, int Failed, IReadOnlyList<string> RunDirs);
