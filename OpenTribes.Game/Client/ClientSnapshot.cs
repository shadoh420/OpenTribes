namespace OpenTribes.Game;

/// <summary>Captures and restores the client world and event sequence state for fast demo seeking.</summary>
public sealed class ClientSnapshot
{
    private readonly int _playerId;
    private readonly int _serverId;
    private readonly int _alwaysDoneCount;
    private readonly bool _alwaysDone;
    private readonly uint _netTimeMs;

    private readonly bool _dbFinished;
    private readonly int _dbReceived;
    private readonly (int Group, int Count)[] _dbCounts;
    private readonly ((int Group, int Index) Key, ClientDataBlock Block)[] _dbBlocks;

    private readonly ClientPlayerRecord[] _clients;
    private readonly ClientTeam[] _teams;
    private readonly int _humanCount, _playerCount, _teamCount;
    private readonly string _clientHeading, _teamHeading, _lastCommandText;
    private readonly string[] _chat;
    private readonly int[] _chatTypes;
    private readonly bool[] _chatDisplayed;
    private readonly string?[] _objectiveLines;
    private readonly (int Index, string Name)[] _targetNames;
    private readonly int _waypointTarget;
    private readonly double _waypointX, _waypointY;

    private readonly int _guiMode, _lastMove, _controlGhost, _guiModeChanges;
    private readonly bool _scoreFlag, _hasControl, _playGuiLoaded;
    private readonly double _damageFlash;
    private readonly string _controlClass;
    private readonly (string Key, object? Value)[] _controlState;
    private readonly int[] _itemCounts;
    private readonly uint[] _shopping, _buying, _visible;
    private readonly ClientCommandSlot[] _commandSlots;
    private readonly (long X, long Y)? _waypoint;
    private readonly uint _firstMove;

    private readonly ClientGhost[] _ghosts;
    private readonly int[] _alwaysIndexes;

    private readonly int _expectedSeq;
    private readonly (int Seq, DecodedEvent Event)[] _pendingEvents;
    private readonly uint _intervalMs, _packetBytes;

    private ClientSnapshot(ClientGameConnection conn)
    {
        var w = conn.World;
        _playerId = w.PlayerId;
        _serverId = w.ServerId;
        _alwaysDoneCount = w.AlwaysDoneCount;
        _alwaysDone = w.AlwaysDone;
        _netTimeMs = w.NetTimeMs;

        _dbFinished = w.DataBlocks.Finished;
        _dbReceived = w.DataBlocks.Received;
        _dbCounts = [.. w.DataBlocks.Counts.Select(kv => (kv.Key, kv.Value))];
        _dbBlocks = [.. w.DataBlocks.Blocks.Select(kv => (kv.Key, kv.Value))];

        var pm = w.Players;
        _clients = [.. pm.Clients.Values.Select(ClonePlayer)];
        _teams = [.. pm.Teams.Values.Select(CloneTeam)];
        _humanCount = pm.HumanCount;
        _playerCount = pm.PlayerCount;
        _teamCount = pm.TeamCount;
        _clientHeading = pm.ClientHeading;
        _teamHeading = pm.TeamHeading;
        _lastCommandText = pm.LastCommandText;
        var chatSkip = Math.Max(0, pm.Chat.Count - 24);
        _chat = [.. pm.Chat.Skip(chatSkip)];
        _chatTypes = [.. pm.ChatTypes.Skip(chatSkip)];
        _chatDisplayed = [.. pm.ChatDisplayed.Skip(chatSkip)];
        _objectiveLines = (string?[])pm.ObjectiveLines.Clone();
        _targetNames = [.. pm.TargetNames.Select(kv => (kv.Key, kv.Value))];
        _waypointTarget = pm.WaypointTarget;
        _waypointX = pm.WaypointX;
        _waypointY = pm.WaypointY;

        var psc = w.Psc;
        _guiMode = psc.GuiMode;
        _scoreFlag = psc.ScoreFlag;
        _lastMove = psc.LastMove;
        _hasControl = psc.HasControl;
        _damageFlash = psc.DamageFlash;
        _controlGhost = psc.ControlGhost;
        _controlClass = psc.ControlClass;
        _controlState = [.. psc.ControlState.Select(kv => (kv.Key, CloneValue(kv.Value)))];
        _itemCounts = (int[])psc.ItemCounts.Clone();
        _shopping = (uint[])psc.Shopping.Clone();
        _buying = (uint[])psc.Buying.Clone();
        _visible = (uint[])psc.Visible.Clone();
        _commandSlots = (ClientCommandSlot[])psc.CommandSlots.Clone();
        _waypoint = psc.Waypoint;
        _guiModeChanges = psc.GuiModeChanges;
        _playGuiLoaded = psc.PlayGuiLoaded;
        _firstMove = psc.FirstMove;

        _ghosts = [.. w.Ghosts.All().Select(CloneGhost)];
        _alwaysIndexes = w.Ghosts.SnapshotAlwaysIndexes();

        _expectedSeq = conn.Events.ExpectedSeq;
        _pendingEvents = [.. conn.Events.SnapshotPending()];
        _intervalMs = conn.IntervalMs;
        _packetBytes = conn.PacketBytes;
    }

    /// <summary>Creates a snapshot of the connection and client world.</summary>
    /// <param name="conn">The connection to capture.</param>
    /// <returns>The saved snapshot.</returns>
    public static ClientSnapshot Capture(ClientGameConnection conn) => new(conn);

    /// <summary>Restores the saved state into the connection and client world.</summary>
    /// <param name="conn">The connection to restore.</param>
    public void Restore(ClientGameConnection conn)
    {
        var w = conn.World;
        w.PlayerId = _playerId;
        w.ServerId = _serverId;
        w.AlwaysDoneCount = _alwaysDoneCount;
        w.AlwaysDone = _alwaysDone;
        w.NetTimeMs = _netTimeMs;

        var db = w.DataBlocks;
        db.Clear();
        db.Finished = _dbFinished;
        db.Received = _dbReceived;
        foreach (var (group, count) in _dbCounts)
            db.Counts[group] = count;
        foreach (var (key, block) in _dbBlocks)
            db.Blocks[key] = block;

        var pm = w.Players;
        pm.Clear();
        foreach (var c in _clients)
            pm.Clients[c.Id] = ClonePlayer(c);
        foreach (var t in _teams)
            pm.Teams[t.Index] = CloneTeam(t);
        pm.HumanCount = _humanCount;
        pm.PlayerCount = _playerCount;
        pm.TeamCount = _teamCount;
        pm.ClientHeading = _clientHeading;
        pm.TeamHeading = _teamHeading;
        pm.LastCommandText = _lastCommandText;
        pm.Chat.AddRange(_chat);
        pm.ChatTypes.AddRange(_chatTypes);
        pm.ChatDisplayed.AddRange(_chatDisplayed);
        Array.Copy(_objectiveLines, pm.ObjectiveLines, Math.Min(_objectiveLines.Length, pm.ObjectiveLines.Length));
        pm.TargetNames.Clear();
        foreach (var (index, name) in _targetNames)
            pm.TargetNames[index] = name;
        pm.WaypointTarget = _waypointTarget;
        pm.WaypointX = _waypointX;
        pm.WaypointY = _waypointY;

        var psc = w.Psc;
        psc.Reset();
        psc.GuiMode = _guiMode;
        psc.ScoreFlag = _scoreFlag;
        psc.LastMove = _lastMove;
        psc.HasControl = _hasControl;
        psc.DamageFlash = _damageFlash;
        psc.ControlGhost = _controlGhost;
        psc.ControlClass = _controlClass;
        psc.ControlState = new Dictionary<string, object?>(_controlState.Length, StringComparer.Ordinal);
        foreach (var (key, value) in _controlState)
            psc.ControlState[key] = CloneValue(value);
        Array.Copy(_itemCounts, psc.ItemCounts, psc.ItemCounts.Length);
        Array.Copy(_shopping, psc.Shopping, psc.Shopping.Length);
        Array.Copy(_buying, psc.Buying, psc.Buying.Length);
        Array.Copy(_visible, psc.Visible, psc.Visible.Length);
        Array.Copy(_commandSlots, psc.CommandSlots, psc.CommandSlots.Length);
        psc.Waypoint = _waypoint;
        psc.GuiModeChanges = _guiModeChanges;
        psc.PlayGuiLoaded = _playGuiLoaded;
        psc.FirstMove = _firstMove;

        w.Ghosts.RestoreState(_ghosts.Select(CloneGhost), _alwaysIndexes);

        conn.Events.RestoreState(_expectedSeq, _pendingEvents);
        conn.IntervalMs = _intervalMs;
        conn.PacketBytes = _packetBytes;
    }

    private static ClientPlayerRecord ClonePlayer(ClientPlayerRecord p) => new()
    {
        Id = p.Id,
        Ai = p.Ai,
        Name = p.Name,
        Skin = p.Skin,
        Voice = p.Voice,
        Male = p.Male,
        Commander = p.Commander,
        CmdTarget = p.CmdTarget,
        CmdWaypointX = p.CmdWaypointX,
        CmdWaypointY = p.CmdWaypointY,
        CmdIssuer = p.CmdIssuer,
        Team = p.Team,
        CommandStatus = p.CommandStatus,
        Selected = p.Selected,
        Expanded = p.Expanded,
        ScoreText = p.ScoreText,
        SortValue = p.SortValue,
        PingMs = p.PingMs,
        Loss = p.Loss,
        ControlGhost = p.ControlGhost,
        OwnedGhost = p.OwnedGhost,
    };

    private static ClientTeam CloneTeam(ClientTeam t) => new()
    {
        Index = t.Index,
        Name = t.Name,
        Skin = t.Skin,
        ScoreText = t.ScoreText,
        SortValue = t.SortValue,
    };

    private static ClientGhost CloneGhost(ClientGhost g)
    {
        var copy = new ClientGhost
        {
            Index = g.Index,
            Tag = g.Tag,
            Class = g.Class,
            ObjectValue = g.ObjectValue,
            Registered = g.Registered,
            Updates = g.Updates,
        };
        foreach (var kv in g.State)
            copy.State[kv.Key] = CloneValue(kv.Value);
        return copy;
    }

    private static object? CloneValue(object? v) => v switch
    {
        double[] d => (double[])d.Clone(),
        List<object?> l => l.Select(CloneValue).ToList(),
        object?[] a => a.Select(CloneValue).ToArray(),
        _ => v,
    };
}
