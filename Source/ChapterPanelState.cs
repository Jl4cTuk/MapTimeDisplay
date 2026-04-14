using Microsoft.Xna.Framework;
using Monocle;
using System.Collections.Generic;
using System.Linq;

namespace Celeste.Mod.MapTimeDisplay;

internal sealed class ChapterPanelState {
    public OuiChapterPanel Panel { get; }
    public TimePlayedCounter Counter { get; }
    public Vector2 CounterOffset { get; set; }
    public float AppliedLobbyHeightBonus { get; set; }

    private readonly Dictionary<string, TrackedStatRow> rowsById = new();

    public ChapterPanelState(OuiChapterPanel panel, TimePlayedCounter counter) {
        Panel = panel;
        Counter = counter;
    }

    public void RegisterOrReplace(TrackedStatRow row) {
        rowsById[row.Id] = row;
    }

    public void ReplaceExternalRows(IEnumerable<Component> rows) {
        foreach (string key in rowsById.Where(pair => pair.Value.IsExternal).Select(pair => pair.Key).ToArray()) {
            rowsById.Remove(key);
        }

        int index = 0;
        foreach (Component row in rows) {
            RegisterOrReplace(new TrackedStatRow($"external:{index}", StatRowKind.External, row, isVanilla: false, isExternal: true));
            index++;
        }
    }

    public int GetVisibleTrackedExternalRowCount() {
        return rowsById.Values.Count(row => row.IsExternal && row.Visible);
    }

    public IReadOnlyList<TrackedStatRow> GetVisibleRows() {
        return rowsById.Values.Where(row => row.Visible).OrderBy(GetSortOrder).ToArray();
    }

    public IReadOnlyList<TrackedStatRow> GetAllRows() {
        return rowsById.Values.OrderBy(GetSortOrder).ToArray();
    }

    private static int GetSortOrder(TrackedStatRow row) {
        return row.Kind switch {
            StatRowKind.Heart => 0,
            StatRowKind.Strawberries => 1,
            StatRowKind.Deaths => 2,
            StatRowKind.External => 3,
            StatRowKind.TimePlayed => 4,
            _ => 100
        };
    }
}
