namespace Slate.Core;

// Whole-document snapshots keep mixed ink, image and page edits in one undo sequence.
// Both a count and a byte budget bound memory usage for image-heavy documents.
public sealed class BoardHistory
{
    private readonly List<byte[]> undo = [];
    private readonly List<byte[]> redo = [];
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public void Push(BoardDocument before)
    {
        undo.Add(BoardJson.Encode(before));
        redo.Clear();
        while (undo.Count > 80 || undo.Count > 1 && undo.Sum(s => (long)s.Length) > 96_000_000) undo.RemoveAt(0);
    }
    public BoardDocument Undo(BoardDocument current)
    {
        if (!CanUndo) return current;
        redo.Add(BoardJson.Encode(current));
        var bytes = undo[^1]; undo.RemoveAt(undo.Count - 1);
        return BoardJson.Decode(bytes);
    }
    public BoardDocument Redo(BoardDocument current)
    {
        if (!CanRedo) return current;
        undo.Add(BoardJson.Encode(current));
        var bytes = redo[^1]; redo.RemoveAt(redo.Count - 1);
        return BoardJson.Decode(bytes);
    }
    public void Clear() { undo.Clear(); redo.Clear(); }
}
