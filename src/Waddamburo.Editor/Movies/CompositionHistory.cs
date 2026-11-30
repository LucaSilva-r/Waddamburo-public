using System.Text.Json.Nodes;
using Waddamburo.Game.Scenes;

namespace Waddamburo.Editor;

public sealed class CompositionHistory
{
    private sealed record Step(byte[] State, int Selection);
    private readonly Stack<Step> _undo = new(), _redo = new();
    private byte[] _current;
    public CompositionHistory(TextureTextComposition composition) => _current = composition.Encode();

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public bool Record(TextureTextComposition composition, int previousSelection, bool continues)
    {
        var next = composition.Encode();
        if (next.AsSpan().SequenceEqual(_current)) return false;
        if (!continues || !CanUndo) _undo.Push(new(_current, previousSelection));
        _redo.Clear();
        _current = next;
        return true;
    }

    public bool Restore(bool redo, int width, int height, ref TextureTextComposition composition, ref int selection)
    {
        var from = redo ? _redo : _undo;
        if (!from.TryPop(out var step)) return false;
        (redo ? _undo : _redo).Push(new(_current, selection));
        _current = step.State;
        composition = TextureTextComposition.Read(JsonNode.Parse(step.State), width, height);
        selection = Math.Clamp(step.Selection, 0, Math.Max(0, composition.Boxes.Count - 1));
        return true;
    }
}
