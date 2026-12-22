using Microsoft.ML.OnnxRuntime;

namespace NekoOrganize.Core.Engine;

/// <summary>ONNX 모델 세션을 한 곳에서 만들고 쥠 (CPU로만 돎 — 글 읽는 모델이 GPU에서 틀린 글을 내서)</summary>
/// <param name="modelDirs">모델 파일을 찾을 폴더들 (앞의 것 먼저)</param>
public sealed class OnnxEnv(IReadOnlyList<string> modelDirs) : IDisposable
{
    private readonly Dictionary<string, InferenceSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    /// <summary>모델 파일의 자리</summary>
    /// <returns>그 파일이 있는 첫 폴더의 경로. 어디에도 없으면 첫 폴더 아래의 경로</returns>
    public string ModelPath(string fileName) =>
        modelDirs.Select(d => Path.Combine(d, fileName)).FirstOrDefault(File.Exists) ?? Path.Combine(modelDirs[0], fileName);

    /// <summary>모델 파일이 있는지</summary>
    public bool ModelExists(string fileName) => File.Exists(ModelPath(fileName));

    /// <summary>모델 세션을 가져옴 (없으면 만들어 둠)</summary>
    /// <param name="fileName">모델 파일 이름</param>
    /// <returns>세션 (이 객체가 Dispose될 때 닫힘)</returns>
    public InferenceSession Get(string fileName)
    {
        lock (_lock)
        {
            if (_sessions.TryGetValue(fileName, out var session)) return session;
            var path = ModelPath(fileName);
            // 준비 단계가 먼저 걸러야 하지만, 빠졌으면 여기서 까닭을 말함
            if (!File.Exists(path)) throw new FileNotFoundException(Loc.F($"글 읽는 모델이 없다냥: {fileName}"), path);
            return _sessions[fileName] = new InferenceSession(path);
        }
    }

    /// <summary>만든 세션을 모두 놓음</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var session in _sessions.Values) session.Dispose();
            _sessions.Clear();
        }
    }
}
