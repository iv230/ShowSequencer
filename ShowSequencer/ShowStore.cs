using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShowSequencer;

// Owns only the show files it successfully loaded or saved. Unknown/broken files
// are reported and left untouched, never deleted by an unrelated editor save.
public sealed class ShowStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };
    private readonly Dictionary<Show, string> paths = new();
    public string DirectoryPath { get; }
    public List<string> Warnings { get; } = new();

    public ShowStore(string pluginDirectory)
    {
        DirectoryPath = Path.GetFullPath(Path.Combine(pluginDirectory, "shows"));
        Directory.CreateDirectory(DirectoryPath);
    }

    public List<Show> Load()
    {
        paths.Clear();
        Warnings.Clear();
        var shows = new List<Show>();
        var ids = new HashSet<Guid>();
        foreach (var file in Directory.EnumerateFiles(DirectoryPath, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var show = Read(file);
                if (!ids.Add(show.Id)) throw new InvalidDataException("Identifiant de show dupliqué.");
                paths.Add(show, file);
                shows.Add(show);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                Warnings.Add($"{Path.GetFileName(file)} : {ex.Message}");
            }
        }
        return shows.OrderBy(s => s.Order).ToList();
    }

    public void SaveAll(IReadOnlyCollection<Show> shows)
    {
        if (shows.Select(s => s.Id).Distinct().Count() != shows.Count)
            throw new InvalidDataException("Identifiants de shows dupliqués.");
        // Finish writes before attempting deletions. A failed write never deletes another show.
        var order = 0;
        foreach (var show in shows)
        {
            show.Order = order++;
            Save(show);
        }
        var removed = paths.Keys.Where(s => !shows.Contains(s)).ToArray();
        foreach (var show in removed)
        {
            File.Delete(paths[show]);
            paths.Remove(show);
        }
    }

    public void Save(Show show)
    {
        var file = paths.TryGetValue(show, out var existing) ? existing : PathFor(show.Id);
        var json = Serialize(show);
        if (!File.Exists(file) || File.ReadAllText(file) != json)
            WriteAtomic(file, json);
        paths[show] = file;
    }

    // Idempotent migration: a crash before saving the general config cannot
    // duplicate shows when the old embedded array is retried at the next load.
    public void MigrateLegacy(string configPath)
    {
        if (!File.Exists(configPath)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(configPath));
        if (!doc.RootElement.TryGetProperty("Shows", out var array)) return;
        if (array.ValueKind != JsonValueKind.Array) throw new InvalidDataException("L'ancien tableau Shows est invalide.");
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            var show = Parse(element.GetRawText());
            show.Order = index;
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(index++ + ":" + element.GetRawText()));
            show.Id = new Guid(hash.AsSpan(0, 16));
            var target = PathFor(show.Id);
            if (!File.Exists(target)) WriteAtomic(target, Serialize(show));
            else if (Read(target).Id != show.Id)
                throw new InvalidDataException("Un fichier empêche la migration d'un show.");
        }
    }

    public static Show Read(string file)
    {
        if (new FileInfo(file).Length > 16 * 1024 * 1024)
            throw new InvalidDataException("Le fichier de show dépasse 16 Mio.");
        return Parse(File.ReadAllText(file));
    }

    public static Show Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        // Explicit shape check prevents an unrelated JSON being imported as an empty show.
        Require(root, "Name", JsonValueKind.String);
        Require(root, "Sequences", JsonValueKind.Array);
        foreach (var sequence in root.GetProperty("Sequences").EnumerateArray())
        {
            Require(sequence, "Name", JsonValueKind.String);
            Require(sequence, "Messages", JsonValueKind.Array);
            foreach (var message in sequence.GetProperty("Messages").EnumerateArray())
            {
                Require(message, "Text", JsonValueKind.String);
                Require(message, "TimeMs", JsonValueKind.Number);
                if (!message.GetProperty("TimeMs").TryGetInt64(out _))
                    throw new InvalidDataException("TimeMs doit être un entier en millisecondes.");
            }
        }
        var show = JsonSerializer.Deserialize<Show>(json, JsonOptions)
            ?? throw new InvalidDataException("Show JSON vide.");
        if (show.Id == Guid.Empty) show.Id = Guid.NewGuid();
        // Timing/text constraints are intentionally NOT checked here. Such shows
        // must be importable/editable, while the normal playback validation blocks them.
        return show;
    }

    public static string Serialize(Show show) => JsonSerializer.Serialize(show, JsonOptions);

    public static string SuggestedFileName(Show show)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat("<>:\"/\\|?*").ToHashSet();
        var name = new string(show.Name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (name.Length > 80) name = name[..80];
        return (name.Length == 0 ? "show" : name) + ".json";
    }

    public void Export(string json, string destination)
    {
        var full = Path.GetFullPath(destination);
        if (string.Equals(Path.GetDirectoryName(full), DirectoryPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Exportez hors du dossier shows pour préserver les fichiers de travail.");
        Parse(json); // Structural check only; a show with edit errors can still be exported.
        WriteAtomic(full, json);
    }

    private string PathFor(Guid id) => Path.Combine(DirectoryPath, id.ToString("N") + ".json");

    private static void Require(JsonElement parent, string name, JsonValueKind kind)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var value) || value.ValueKind != kind)
            throw new InvalidDataException($"Structure de show invalide : champ {name} manquant ou incorrect.");
    }

    private static void WriteAtomic(string path, string json)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var bytes = Encoding.UTF8.GetBytes(json);
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
