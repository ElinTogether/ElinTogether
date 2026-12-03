using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;

namespace ElinTogether.Patches;

/// <summary>
///     GameIO.SaveGame deletes every numbered map folder of the save whose zone is not in game.spatials.map. A game whose
///     spatial table was cut short (a world only partly in memory) then wipes the world's other maps from the disk on
///     its next save, and the public world's store received such a save on 2026-12-01 (1859 files -> 26: every base
///     gone, issues 97, 101, 102). A sweep that would remove most of the maps is not done: the folders stay (a leftover
///     map folder costs only disk), the save goes on, and the log says so
/// </summary>
[HarmonyPatch]
internal static class UnusedMapSweepGuard
{
    // (not const: the bench lowers them)
    internal static int MinMaps = 8;
    internal static float MaxShare = 0.5f;

    private static HashSet<string>? _spared;

    internal static int SparedLast { get; private set; }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(GameIO), nameof(GameIO.SaveGame))]
    internal static void BeforeSave()
    {
        _spared = null;
        SparedLast = 0;
        try {
            var maps = EClass.game?.spatials?.map;
            if (maps is null || !Directory.Exists(GameIO.pathCurrentSave)) {
                return;
            }

            var all = 0;
            var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in new DirectoryInfo(GameIO.pathCurrentSave).GetDirectories()) {
                if (!int.TryParse(dir.Name, out var uid)) {
                    continue;
                }

                all++;
                if (!maps.ContainsKey(uid)) {
                    gone.Add(Path.GetFullPath(dir.FullName).TrimEnd('\\', '/'));
                }
            }

            if (gone.Count >= MinMaps && gone.Count > all * MaxShare) {
                _spared = gone;
                SparedLast = gone.Count;
                EmpLog.Warning("Save: {Gone} of the {All} map folders of {Save} have no zone in the game ({Zones} zones): " +
                               "not deleted, the game's world looks cut short", gone.Count, all, Game.id, maps.Count);
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            EmpLog.Debug(ex, "Save: the map folders could not be counted");
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(IO), nameof(IO.DeleteDirectory), typeof(string))]
    internal static bool BeforeDelete(string path)
    {
        if (_spared is null) {
            return true;
        }

        try {
            return !_spared.Contains(Path.GetFullPath(path.Replace("\\\\?\\", "")).TrimEnd('\\', '/'));
        } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) {
            return true;
        }
    }

    [HarmonyFinalizer]
    [HarmonyPatch(typeof(GameIO), nameof(GameIO.SaveGame))]
    internal static Exception? AfterSave(Exception? __exception)
    {
        _spared = null;
        return __exception;
    }
}
