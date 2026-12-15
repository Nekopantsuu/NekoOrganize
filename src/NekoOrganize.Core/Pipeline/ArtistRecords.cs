// 작가 폴더 방식 정리의 기록 모으기: 완료·moved.json 기록을 모아 두었다가 작가가 바뀌거나 쌓이면 기록 파일마다 한 번에 씀
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Pipeline;

/// <summary>옮긴 것의 기록을 모아 둠 — 작가가 바뀌거나 쌓이면 기록 파일마다 한 번에 씀 (줄마다 기록 파일 전체를 다시 쓰지 않게)</summary>
internal sealed class ArtistRecords
{
    /// <summary>이만큼 쌓이면 씀 (전원이 나가도 잃는 기록을 줄임)</summary>
    internal const int WriteEvery = 64;
    private readonly Dictionary<string, (List<string> Remove, List<DoneEntry> Add)> _done = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<MoveRecord>> _moves = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string File, ArtistPlanItem Item, string MovedTo)> _lines = [];
    private string? _artist;

    /// <summary>이 작가의 묶음 앞에서 쌓인 것을 써야 하는지 (다른 작가로 넘어감·많이 쌓임)</summary>
    public bool Due(string artist) =>
        _lines.Count >= WriteEvery || (_artist != null && !string.Equals(_artist, artist, StringComparison.OrdinalIgnoreCase));

    /// <summary>완료 기록에 더할 줄</summary>
    public void Done(string artist, string doneFolder, ArtistPlanItem item, DoneEntry entry, string movedTo)
    {
        DoneOf(doneFolder).Add.Add(entry);
        Note(artist, Path.Combine(doneFolder, DoneShelf.RecordFile), item, movedTo);
    }

    /// <summary>완료 기록에서 지울 작품 폴더 이름 (완료를 떠난 작품)</summary>
    public void Forget(string artist, string doneFolder, ArtistPlanItem item, string name, string movedTo)
    {
        DoneOf(doneFolder).Remove.Add(name);
        Note(artist, Path.Combine(doneFolder, DoneShelf.RecordFile), item, movedTo);
    }

    /// <summary>중복·학습의 moved.json에 더할 기록</summary>
    public void Moved(string artist, string folder, ArtistPlanItem item, MoveRecord record)
    {
        if (!_moves.TryGetValue(folder, out var list)) _moves[folder] = list = [];
        list.Add(record);
        Note(artist, Path.Combine(folder, HoldFolder.RecordFile), item, record.To);
    }

    /// <summary>쌓인 기록을 기록 파일마다 한 번에 씀 (완료 기록은 지울 줄을 먼저 지우고 더함)</summary>
    /// <returns>못 쓴 기록이 있는 줄과 그 경고 (줄마다 하나)</returns>
    public List<(ArtistPlanItem Item, string MovedTo, string Warning)> Write()
    {
        var failed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (folder, (remove, add)) in _done)
            Try(Path.Combine(folder, DoneShelf.RecordFile), () => DoneShelf.Update(folder, remove, add));
        foreach (var (folder, list) in _moves)
            Try(Path.Combine(folder, HoldFolder.RecordFile), () => HoldFolder.AppendRecords(folder, list));
        var warned = _lines.Where(l => failed.ContainsKey(l.File)).GroupBy(l => l.Item, ReferenceEqualityComparer.Instance)
            .Select(g => g.First()).Select(l => (l.Item, l.MovedTo, failed[l.File])).ToList();
        _done.Clear();
        _moves.Clear();
        _lines.Clear();
        _artist = null;
        return warned;

        void Try(string file, Action write)
        {
            try { write(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                failed[file] = Loc.F($"옮겼지만 기록을 쓰지 못했다냥 — {ex.Message}");
            }
        }
    }

    /// <summary>완료 폴더 하나의 쌓인 기록</summary>
    private (List<string> Remove, List<DoneEntry> Add) DoneOf(string doneFolder)
    {
        if (!_done.TryGetValue(doneFolder, out var pending)) _done[doneFolder] = pending = ([], []);
        return pending;
    }

    /// <summary>그 줄이 그 기록 파일을 기다림을 적어 둠 (못 쓰면 그 줄에 경고)</summary>
    private void Note(string artist, string file, ArtistPlanItem item, string movedTo)
    {
        _artist = artist;
        _lines.Add((file, item, movedTo));
    }
}
