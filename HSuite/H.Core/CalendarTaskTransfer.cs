using System;
using System.IO;
using System.Text.Json;

namespace H.Core;

// Strictly local, explicit hand-off. No background access to ToDo or user files.
public sealed record CalendarTaskTransfer(int Version, Guid EventId, DateTime Date, string Title)
{
    public bool IsValid => Version == 1 && EventId != Guid.Empty && Date.Date == Date &&
        Date.Year is >= 1900 and <= 2200 && !string.IsNullOrWhiteSpace(Title) &&
        Title.Length <= 160 && !Title.Contains('\r') && !Title.Contains('\n');
    public static CalendarTaskTransfer Read(string path)
    {
        using var f = File.OpenRead(path);
        if (f.Length is < 2 or > 8192) throw new InvalidDataException("Invalid task package size.");
        var result = JsonSerializer.Deserialize<CalendarTaskTransfer>(f);
        return result is { IsValid:true } ? result : throw new InvalidDataException("Invalid task package.");
    }
    public void Write(string path)
    {
        if (!IsValid) throw new InvalidDataException("Invalid task package.");
        var data = JsonSerializer.Serialize(this);
        using var stream = new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None);
        using var writer = new StreamWriter(stream);
        writer.Write(data);
    }
}
