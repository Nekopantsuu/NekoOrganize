namespace NekoOrganize.Core.Tests;

/// <summary>환경변수·현재 폴더·화면 언어처럼 프로세스 전체가 같이 쓰는 상태를 바꾸는 시험 묶음 — 다른 시험과 동시에 돌지 않는다.
/// NEKOORG_SETTINGS 같은 환경변수나 Loc.Lang을 바꾸는 시험 클래스에는 [Collection(EnvCollection.Name)]을 붙인다.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EnvCollection
{
    public const string Name = "Env";
}
