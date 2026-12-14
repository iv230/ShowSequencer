using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text;
using Dalamud.Configuration;

namespace ShowSequencer;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;
    public bool ShowFilesInitialized { get; set; }
    [Newtonsoft.Json.JsonIgnore]
    [System.Text.Json.Serialization.JsonIgnore]
    public List<Show> Shows { get; set; } = new();
}

[Serializable]
public sealed class Show
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int Order { get; set; }
    public string Name { get; set; } = "Nouveau show";
    public List<Sequence> Sequences { get; set; } = new();
}

[Serializable]
public sealed class Sequence
{
    public string Name { get; set; } = "Nouvelle séquence";
    public List<Message> Messages { get; set; } = new();
}

[Serializable]
public sealed class Message
{
    public long TimeMs { get; set; }
    public string Text { get; set; } = "";
}

public static class SequenceRules
{
    public const long MinimumIntervalMs = 2000;
    // Upper bound keeps decimal editing and long arithmetic exact and useful.
    public const long MaximumTimeMs = 604800000; // Seven days.

    public static string? Validate(Sequence sequence)
    {
        if (sequence.Messages.Count == 0)
            return "Ajoutez au moins un message.";
        for (var i = 0; i < sequence.Messages.Count; i++)
        {
            var error = ValidateMessage(sequence, sequence.Messages[i]);
            if (error != null) return $"Message n°{i + 1} : {error}";
        }
        return null;
    }

    public static string? ValidateMessage(Sequence sequence, Message message)
    {
        var timeError = ValidateTime(sequence, message);
        if (timeError != null) return timeError;
        if (string.IsNullOrWhiteSpace(message.Text)) return "Texte vide.";
        if (message.Text.Contains('\0')) return "Le texte contient un caractère nul interdit.";
        var bytes = Encoding.UTF8.GetByteCount(MessageText.ForChat(message.Text));
        if (bytes > 500) return $"Texte trop long : {bytes}/500 octets UTF-8 (commande comprise).";
        return null;
    }

    public static string? ValidateTime(Sequence sequence, Message message)
    {
        if (message.TimeMs < 0 || message.TimeMs > MaximumTimeMs)
            return "Temps hors limites (0 à 10080:00).";
        return CanSetTime(sequence, message, message.TimeMs)
            ? null : "Il faut au moins 2 secondes entre deux messages.";
    }

    public static bool CanSetTime(Sequence sequence, Message message, long timeMs) =>
        timeMs >= 0 && timeMs <= MaximumTimeMs &&
        sequence.Messages.All(other => ReferenceEquals(other, message) ||
            Math.Abs((decimal)other.TimeMs - timeMs) >= MinimumIntervalMs);
}

public static class MessageText
{
    // One textarea is still one chat message; paragraph breaks become spaces on send.
    public static string ForChat(string text) => text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
}

public static class MessageTime
{
    public static string Format(long ms)
    {
        var absolute = Math.Abs((decimal)ms);
        var seconds = ((absolute % 60000) / 1000m).ToString(absolute >= 60000 ? "00.###" : "0.###", CultureInfo.InvariantCulture);
        var result = absolute >= 60000
            ? decimal.Truncate(absolute / 60000).ToString(CultureInfo.InvariantCulture) + ":" + seconds
            : seconds;
        return ms < 0 ? "-" + result : result;
    }

    // Syntax only: valid but out-of-range/conflicting times remain editable and saved.
    public static bool TryParse(string input, out long ms)
    {
        ms = 0;
        var text = input.Trim().Replace(',', '.');
        var negative = text.StartsWith("-", StringComparison.Ordinal);
        if (negative || text.StartsWith("+", StringComparison.Ordinal)) text = text[1..];
        var parts = text.Split(':');
        if (parts.Length < 1 || parts.Length > 2) return false;
        long minutes = 0;
        if (parts.Length == 2 && (!long.TryParse(parts[0], NumberStyles.None,
            CultureInfo.InvariantCulture, out minutes) || minutes > long.MaxValue / 60000 + 1)) return false;
        if (!decimal.TryParse(parts[parts.Length - 1], NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var seconds) || seconds < 0 ||
            seconds > long.MaxValue / 1000m + 60 || (parts.Length == 2 && seconds >= 60)) return false;
        var total = decimal.Round(minutes * 60000m + seconds * 1000m, 0, MidpointRounding.AwayFromZero);
        if (negative) total = -total;
        if (total < long.MinValue || total > long.MaxValue) return false;
        ms = (long)total;
        return true;
    }
}
