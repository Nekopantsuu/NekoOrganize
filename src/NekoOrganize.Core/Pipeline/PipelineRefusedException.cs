namespace NekoOrganize.Core.Pipeline;

/// <summary>작업을 시작할 수 없음 (라이브러리 폴더가 없음, 찾은 뒤 설정이 바뀐 옛 계획 등)</summary>
/// <remarks>버그가 아니라 사용자가 풀 수 있는 까닭 → 화면은 글을 그대로 보임 (다른 예외는 기록하고 오류로 알림)</remarks>
public sealed class PipelineRefusedException(string message) : Exception(message);
