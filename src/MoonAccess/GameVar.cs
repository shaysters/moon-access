using ScenarioForge;
using UnityEngine;

namespace MoonAccess;

/// <summary>
/// One of the game's own variables, found by name. The game replaces the
/// GameVariable objects when it loads data, so the object is looked up again
/// each time through its set and place in the list, which is cheap.
/// </summary>
internal sealed class GameVar
{
    private readonly string _name;
    private GameVariableSet? _set;
    private int _index;
    private float _nextSearch;

    internal GameVar(string name) => _name = name;

    /// <summary>Null when this game has no such variable, or it is not loaded yet.</summary>
    internal GameVariable? Get()
    {
        if (_set != null)
        {
            var list = _set.data.gameVariables;
            if (_index < list.Count && list[_index].name == _name) return list[_index];
            _set = null;
        }
        // Asking for Instance creates the manager when it is missing, so wait for the game to do that.
        if (Time.realtimeSinceStartup < _nextSearch || !GameManagementBehaviour<GameVariablesManager>.HasInstance()) return null;
        _nextSearch = Time.realtimeSinceStartup + 5f;
        foreach (var set in GameManagementBehaviour<GameVariablesManager>.Instance.trackedSets.Values)
        {
            int i = set.data.gameVariables.FindIndex(v => v.name == _name);
            if (i < 0) continue;
            _set = set; _index = i;
            return set.data.gameVariables[i];
        }
        return null;
    }
}
