namespace Csi.Research.Studio;

// Local drawing only. All coordinates are integer centimetres relative to the level's
// top left. Point symbols have no physical extent. No signal can create a plan item.
internal enum PlanKind { Device, Camera, Obstacle }

internal sealed class PlanItem(int id, PlanKind kind)
{
    public int Id { get; } = id;
    public PlanKind Kind { get; } = kind;
    public string Label { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; } = kind == PlanKind.Obstacle ? 50 : 0;
    public int Depth { get; set; } = kind == PlanKind.Obstacle ? 50 : 0;
}

internal sealed class PlanLevel(int id, bool mezzanine)
{
    public const int Grid = 10;
    public int Id { get; } = id;
    public bool Mezzanine { get; } = mezzanine;
    public int Width { get; set; } = 600;
    public int Depth { get; set; } = 400;
    public int Elevation { get; set; }
    public List<PlanItem> Items { get; } = [];
    public HashSet<(PlanItem From, PlanItem To)> Links { get; } = [];
    public PlanItem? Selected { get; set; }

    public void Add(int number, PlanKind kind, bool snap)
    {
        var item = new PlanItem(number, kind);
        int offset = Items.Count % 16;
        Move(item, Width * (1 + offset % 4) / 5, Depth * (1 + offset / 4) / 5, snap);
        Items.Add(item);
        Selected = item;
    }

    public void RemoveSelected()
    {
        if (Selected is not { } item) return;
        Links.RemoveWhere(pair => pair.From == item || pair.To == item);
        Items.Remove(item);
        Selected = Items.LastOrDefault();
    }

    public void Move(PlanItem item, int x, int y, bool snap)
    {
        static int Round(int value) => (int)Math.Round((double)value / Grid, MidpointRounding.AwayFromZero) * Grid;
        item.X = Math.Clamp(snap ? Round(x) : x, 0, Width - item.Width);
        item.Y = Math.Clamp(snap ? Round(y) : y, 0, Depth - item.Depth);
    }
}
