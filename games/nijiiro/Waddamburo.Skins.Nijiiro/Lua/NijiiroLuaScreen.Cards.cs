using Waddamburo.Game.Scores;
using Waddamburo.Skins.Nijiiro.Interpreter;

namespace Waddamburo.Skins.Nijiiro.Lua;

/// <summary>GameConnectStatus, as the scripts compare it.</summary>
public enum NijiiroConnectStatus
{
    None,
    Wait,
    Doing,
    Success,
    Error,
}

/// <summary>
/// The cabinet's card touch as the scripts poll it (BanaPass): the attract starts it, and a card read there is still the
/// one the entry finds, so the flow keeps it across the screens.
/// </summary>
public sealed class NijiiroCardTouch
{
    public NijiiroConnectStatus Status { get; private set; }

    /// <summary>The card read (its player); null: none, or it was rejected.</summary>
    public ScoreProfile? Card { get; private set; }

    /// <summary>The reader waits for this touch's card.</summary>
    public bool Waiting => Status is NijiiroConnectStatus.Wait or NijiiroConnectStatus.Doing;

    /// <summary>The touch ended, with a card or a rejected one.</summary>
    public bool Ended => Status is NijiiroConnectStatus.Success or NijiiroConnectStatus.Error;

    public void Start() => (Status, Card) = (NijiiroConnectStatus.Wait, null);

    public void Finish() => (Status, Card) = (NijiiroConnectStatus.None, null);

    /// <summary>A card is on the reader, its player being looked up.</summary>
    public void Read()
    {
        if (Waiting) Status = NijiiroConnectStatus.Doing;
    }

    public void Accept(ScoreProfile card)
    {
        if (Waiting) (Status, Card) = (NijiiroConnectStatus.Success, card);
    }

    public void Reject()
    {
        if (Waiting) Status = NijiiroConnectStatus.Error;
    }
}

public sealed partial class NijiiroLuaScreen
{
    private void installCards(LuaTable g)
    {
        var touch = _players?.Card;
        g["BanaPass"] = stub("BanaPass", LuaValue.Nil,
            ("StartCardTouch", fn("StartCardTouch", _ => touch?.Start())),
            ("GetCardTouchStatus", fn("GetCardTouchStatus", c => c.Return((int)(touch?.Status ?? NijiiroConnectStatus.None)))));
        g["NetAccess"] = stub("NetAccess", LuaValue.Nil,
            ("GetNetAccessStatus", constant((int)NijiiroConnectStatus.Success)),
            ("ProcQRCheck", constant((int)NijiiroConnectStatus.Success)));
    }
}
