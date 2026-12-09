using System.Collections.Immutable;
using System.Diagnostics;
using HarmonyLib;
using Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel.BlockDetails;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using System.Reflection;
using Avalonia.Threading;
using Keen.Game2.Client.UI.HUD.Toolbar.ToolbarTiles;
using Keen.Game2.Simulation.GameSystems.Toolbars.Actions;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Toolbar;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Mathematics;
using Keen.Game2.Simulation.Utils;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using SE2Core;

namespace SE2ToolbarStates.Game;

/// <summary>
/// Slot state: every toolbar slot whose block or group holds tanks/batteries shows the mode and
/// the average fill under its label.
///
/// The client's copy of a slot doesn't know its blocks (the references are [NoReplicate]), so the
/// SERVER side registers every action tile as it enters the scene, computes each one's state twice
/// a second from its server tick, and keys the text by the reference's label + grid name, which
/// both copies share. The UI thread then appends that text to each client slot's label.
/// </summary>
[FeatureDeclarations]
internal static class Hooks
{
    public static Feature SlotStates = null!;

    private static FieldInfo? _vmTile;

    // Server: live action tiles and the toolbar each belongs to (server thread only).
    private static readonly Dictionary<ToolbarActionTile, BlockToolbarServerComponent> ServerTiles = new();
    // Shared: reference key -> state text, replaced wholesale by the server tick.
    private static volatile Dictionary<string, string> _states = new();

    private static readonly Stopwatch Throttle = Stopwatch.StartNew();
    private static int _uiQueued;

    public static void Declare()
    {
        ToggleMode = Feature.Define("Toggle mode action", f =>
        {
            f.Postfix(typeof(ToolbarActionInfo), ".ctor", typeof(Hooks), nameof(ActionInfoCtor));
            f.Prefix(typeof(BlockToolbarServerComponent), "ActivateTile", typeof(Hooks), nameof(BeforeActivate),
                args: new[] { typeof(ToolbarSelection), typeof(ToolbarActionTile), typeof(bool) });
            f.Prefix(typeof(DetailModelToggleToolbarAction), "TryRun", typeof(Hooks), nameof(ToggleTryRun));
            _actionsProp = f.NeedProperty(typeof(ToolbarActionInfo), "Actions");
            _indexerType = f.NeedType("Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel.BlockDetails.BlockDetailProviderIndexer");
        });

        SlotStates = Feature.Define("Slot state on toolbar", f =>
        {
            f.Postfix(typeof(ToolbarActionTile), "OnAddedToScene", typeof(Hooks), nameof(TileAdded));
            f.Postfix(typeof(ToolbarActionTile), "OnBeforeRemovedFromScene", typeof(Hooks), nameof(TileRemoved));
            // Tiles loaded with the world go through the toolbar's own scene listener, where the JIT
            // inlines the one-line ToolbarActionTile.OnAddedToScene - so the tile hooks above only
            // catch tiles set later. Register / drop the whole toolbar here too.
            f.Postfix(typeof(BlockToolbarServerComponent), "Keen.VRage.Core.Game.Systems.IInSceneListener.OnAddedToScene|OnAddedToScene",
                typeof(Hooks), nameof(ToolbarAdded));
            f.Postfix(typeof(BlockToolbarServerComponent), "Keen.VRage.Core.Game.Systems.IInSceneListener.OnBeforeRemovedFromScene|OnBeforeRemovedFromScene",
                typeof(Hooks), nameof(ToolbarRemoved));
            f.Postfix(typeof(Scene), "Tick", typeof(Hooks), nameof(SceneTick));
            _vmTile = f.NeedField(typeof(ToolbarActionTileViewModel), "_tile");
        });
    }

    private static bool _existingPatched;

    /// <summary>Engine thread, 1 Hz (called by the plugin's pump).</summary>
    public static void Tick()
    {
        // Null until Feature.InstallAll has declared it (the pump may tick before install ends).
        if (ToggleMode == null)
            return;
        try
        {
            ToggleMode.Run(() =>
            {
                if (!_existingPatched)
                    _existingPatched = PatchExistingActionInfos();
            });
        }
        catch (Exception ex) { LogOnce("tick-error", $"Tick failed: {ex.Message}"); }
        // No tile pruning here: tiles leave with their toolbar (ToolbarRemoved) and SceneTick skips
        // other worlds' tiles. Pruning by "current session" raced world loading - this 1 Hz tick
        // still saw the old session after the new world's tiles had registered.
    }

    /// <summary>
    /// The game builds every ToolbarActionInfo once at startup, usually before the plugin patches,
    /// so the ctor postfix misses them: walk the indexer's table and patch the ones already built.
    /// </summary>
    private static bool PatchExistingActionInfos()
    {
        var indexer = AccessTools.Property(_indexerType, "Instance")?.GetValue(null);
        if (Bind.ReadAs<System.Collections.IEnumerable>(indexer, "BlockDetails") is not { } details)
            return false;
        int n = 0;
        foreach (var entry in details)
        {
            var info = Bind.ReadAs<object>(entry, "Value");
            if (Bind.ReadAs<ToolbarActionInfo>(info, "Actions") is { } actions)
            {
                n++;
                AddToggleMode(actions, Bind.ReadAs<Type>(entry, "Key")?.Name ?? "?");
            }
        }
        Log.Write($"Checked {n} existing block action lists for Toggle Mode.");
        return n > 0;
    }

    // ---- toggle mode ----

    public static Feature ToggleMode = null!;
    private static PropertyInfo? _actionsProp;
    private static Type? _indexerType;
    // Mode chosen by the first block of the current activation, so a whole group moves together.
    [ThreadStatic] private static object? _cycleTarget;

    /// <summary>Adds "Toggle Mode" next to "Set Mode" for every detail model with a ContainerMode property.</summary>
    private static void ActionInfoCtor(ToolbarActionInfo __instance, Type serverDetailModel) => AddToggleMode(__instance, serverDetailModel.Name);

    private static void AddToggleMode(ToolbarActionInfo info, string name)
    {
        var list = info.Actions.ToList();
        bool added = false;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is DetailModelSetToolbarAction set && set.Property is PropertyInfo p && p.PropertyType == typeof(ContainerMode)
                && !list.Any(a => a is DetailModelToggleToolbarAction t && t.PropertyName == p.Name))
            {
                list.Insert(i, new DetailModelToggleToolbarAction(p));
                added = true;
                i++;
            }
        }
        if (!added)
            return;
        _actionsProp!.SetValue(info, list.ToImmutableArray());
        Log.Write($"Toggle Mode action added to {name}");
    }

    [ThreadStatic] private static long _cycleAt;

    private static void BeforeActivate()
    {
        _cycleTarget = null;
        LogOnce("activate", "Toolbar activation seen (cycle reset hook fires).");
    }

    /// <summary>Stock toggle only flips bools; for a ContainerMode property cycle Auto -> Charge -> Discharge.</summary>
    private static bool ToggleTryRun(DetailModelToggleToolbarAction __instance, BlockToolbarServerComponent toolbar, Entity block, ref bool __result)
    {
        var prop = __instance.Property;
        if (prop == null || prop.PropertyType != typeof(ContainerMode) || __instance.DetailModel == null)
            return true;
        __result = false;
        var model = toolbar.TryGetDetailModel(block, __instance.DetailModel);
        if (model == null)
            return false;
        var current = (ContainerMode)prop.GetValue(model)!;
        // One activation runs all its blocks back to back; an older target belongs to an earlier
        // press (guards against the reset prefix being skipped).
        if (Stopwatch.GetElapsedTime(_cycleAt).TotalMilliseconds > 50)
            _cycleTarget = null;
        if (_cycleTarget is not ContainerMode target)
        {
            var allowed = AllowedModes(model);
            target = current;
            do target = (ContainerMode)(((int)target + 1) % 3);
            while (allowed != null && !allowed.Contains(target) && target != current);
            _cycleTarget = target;
            _cycleAt = Stopwatch.GetTimestamp();
            LogOnce("cycle", $"Toggle Mode: first use, {current} -> {target}");
        }
        if (target != current)
            prop.SetValue(model, target);
        __result = true;
        return false;
    }

    private static readonly HashSet<string> Logged = new();
    private static void LogOnce(string key, string message)
    {
        lock (Logged)
            if (!Logged.Add(key))
                return;
        Log.Write(message);
    }

    private static List<ContainerMode>? AllowedModes(object model)
    {
        var raw = Bind.ReadAs<System.Collections.IEnumerable>(model, "AllowedModes");
        return raw?.OfType<ContainerMode>().ToList();
    }

    // ---- server side ----

    private static void TileAdded(ToolbarActionTile __instance, BlockToolbarServerComponent toolbar)
    {
        lock (ServerTiles)
            ServerTiles[__instance] = toolbar;
    }

    private static void TileRemoved(ToolbarActionTile __instance)
    {
        lock (ServerTiles)
            ServerTiles.Remove(__instance);
    }

    private static void ToolbarAdded(BlockToolbarServerComponent __instance)
    {
        int n = 0;
        lock (ServerTiles)
            foreach (var row in __instance.Tiles)
                foreach (var tile in row)
                    if (tile is ToolbarActionTile action)
                    {
                        ServerTiles[action] = __instance;
                        n++;
                    }
        if (n > 0)
            LogOnce("toolbarAdded", $"Toolbar entered scene with {n} action tiles (registered).");
    }

    private static void ToolbarRemoved(BlockToolbarServerComponent __instance)
    {
        lock (ServerTiles)
            foreach (var t in ServerTiles.Where(kv => kv.Value == __instance).Select(kv => kv.Key).ToList())
                ServerTiles.Remove(t);
    }

    private static void SceneTick(Scene __instance)
    {
        var server = Sessions.Server;
        if (server == null || !ReferenceEquals(__instance, server.Scene) || Throttle.ElapsedMilliseconds < 500)
            return;
        Throttle.Restart();

        KeyValuePair<ToolbarActionTile, BlockToolbarServerComponent>[] tiles;
        lock (ServerTiles)
            tiles = ServerTiles.ToArray();

        var states = new Dictionary<string, string>();
        var values = new List<object>();
        var fills = new List<double>();
        foreach (var (tile, toolbar) in tiles)
        {
            if (!ReferenceEquals(toolbar.GetSession(), server))
                continue;
            string key = KeyOf(tile);
            if (states.ContainsKey(key))
                continue;
            values.Clear();
            fills.Clear();
            // The property this slot's action reads/writes on each block's detail model.
            var action = tile.Action;
            var prop = action switch
            {
                DetailModelToggleToolbarAction t => t.Property,
                DetailModelSetToolbarAction s => s.Property,
                _ => null,
            };
            var detailType = (action as DetailModelToolbarActionBase)?.DetailModel;
            try
            {
                tile.Reference.EnumerateBlocks(toolbar, block =>
                {
                    foreach (var c in block.Components)
                        if (c is ResourceContainerComponent rc)
                            fills.Add((double)rc.CurrentChargeLevel);
                    if (prop != null && detailType != null && toolbar.TryGetDetailModel(block, detailType) is { } model
                        && Plain(prop.GetValue(model)) is { } value)
                        values.Add(value);
                });
            }
            catch (Exception ex)
            {
                LogOnce("enum:" + ex.GetType().Name, $"Reading slot '{key}' failed: {ex.Message}");
                continue;
            }
            if (SlotState.Format(values, fills) is string text)
                states[key] = text;
        }
        _states = states;
        if (states.Count > 0)
            LogOnce("states", $"Server: {tiles.Length} tiles, {states.Count} with stores, e.g. [{states.First().Key}] = {states.First().Value}");
        else if (tiles.Length > 0)
            LogOnce("nostates", $"Server: {tiles.Length} tiles, none with tanks/batteries yet");

        if (Interlocked.CompareExchange(ref _uiQueued, 1, 0) == 0)
            Dispatcher.UIThread.Post(RefreshSlots);
    }

    private static string KeyOf(ToolbarActionTile tile)
    {
        var r = tile.Reference;
        // Raw (untranslated) names + the block's cell: equal on the server and client copies, and
        // distinct for same-named blocks on one grid.
        string grid = Raw(Bind.ReadAs<object>(r, "GridName"));
        string cell = Bind.ReadAs<object>(r, "OccupiedCell")?.ToString() ?? "";
        // Plus the action: two slots on the same block can show different properties.
        var a = tile.Action;
        return r.GetType().Name + "|" + grid + "|" + Raw(r.Label) + "|" + cell + "|" + a.GetType().Name + ":" + Bind.ReadAs<string>(a, "PropertyName");
    }

    /// <summary>A detail-model value as bool / enum name / double for SlotState, or null if it has no short form.</summary>
    private static object? Plain(object? v) => v switch
    {
        bool b => b,
        Enum e => e.ToString(),
        FixedPoint fp => (double)fp,
        float or double or int or long or short or byte or uint or ulong or ushort => Convert.ToDouble(v),
        _ => null,
    };

    private static string Raw(object? text) => Bind.ReadAs<string>(text, "RawText") ?? text?.ToString() ?? "";

    // ---- client / UI side ----

    private static void RefreshSlots() => SlotStates.Run(() =>
    {
        Interlocked.Exchange(ref _uiQueued, 0);
        SlotOverlay.TextFor = vm =>
            _vmTile?.GetValue(vm) is ToolbarActionTile tile && _states.TryGetValue(KeyOf(tile), out var text) ? text : null;
        SlotOverlay.EnsureStarted(SlotStates.Run);
    });
}
