namespace XPlayer;

public sealed class Track
{
    public string Path { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "Неизвестный исполнитель";
    public string Album { get; set; } = "";
    public string Duration { get; set; } = "";

    public override string ToString() => $"{Title} — {Artist}";
}