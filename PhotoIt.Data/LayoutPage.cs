namespace PhotoIt.Data;

public sealed class LayoutPage
{
    public int Number { get; set; }
    public string? ChapterId { get; set; }
    public string TemplateId { get; set; } = LayoutTemplateIds.OneBig;
    public PageTransition? Transition { get; set; }
    public List<PhotoSlot> Photos { get; set; } = [];
    public PageAppearance Appearance { get; set; } = new();
}


