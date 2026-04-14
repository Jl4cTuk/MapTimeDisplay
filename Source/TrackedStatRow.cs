using Monocle;

namespace Celeste.Mod.MapTimeDisplay;

internal sealed class TrackedStatRow {
    public string Id { get; }
    public StatRowKind Kind { get; }
    public Component Component { get; }
    public bool IsVanilla { get; }
    public bool IsExternal { get; }

    public TrackedStatRow(string id, StatRowKind kind, Component component, bool isVanilla, bool isExternal) {
        Id = id;
        Kind = kind;
        Component = component;
        IsVanilla = isVanilla;
        IsExternal = isExternal;
    }

    public bool Visible => Component.Visible;
}
