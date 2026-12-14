using System.Text.Json;
using Newtonsoft.Json;
using ShowSequencer;

var count = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    count++;
}
void Fails(Action action, string name)
{
    try { action(); }
    catch { count++; return; }
    throw new Exception(name);
}
Show Make(string name) => new()
{
    Name = name,
    Sequences = new() { new Sequence { Name = "Scène", Messages = new()
    {
        new Message { TimeMs = 0, Text = "/y Bonjour" },
        new Message { TimeMs = 2000, Text = "/y À bientôt" },
    } } },
};

foreach (var (text, expected) in new (string, long)[]
{
    ("0", 0), ("0.13", 130), ("1:17.547", 77547), ("1:17,547", 77547),
    ("-1:17.547", -77547), ("10081:00", 604860000),
})
{
    Check(MessageTime.TryParse(text, out var value) && value == expected, "Parse " + text);
    Check(MessageTime.TryParse(MessageTime.Format(value), out var again) && again == value, "Roundtrip " + text);
}
foreach (var ms in new[] { long.MinValue, long.MaxValue, -1, 60000, 77547 })
    Check(MessageTime.TryParse(MessageTime.Format(ms), out var parsed) && parsed == ms, "Long roundtrip " + ms);
foreach (var bad in new[] { "", "abc", "1::17", "1:60", "--1", "1e4", "99999999999999999999999999999999999999" })
    Check(!MessageTime.TryParse(bad, out _), "Reject syntax " + bad);

var show = Make("Étoiles / hiver");
var sequence = show.Sequences[0];
Check(SequenceRules.Validate(sequence) == null, "Exact 2 s accepted");
Check(MessageTime.TryParse("1.5", out var conflict), "Valid conflicting syntax");
sequence.Messages[1].TimeMs = conflict;
Check(SequenceRules.ValidateTime(sequence, sequence.Messages[1]) != null, "Conflict is a constraint");
Check(!new SequenceRunner().Start(show.Name, sequence), "Playback rejects conflict");
sequence.Messages[1].TimeMs = -1000;
Check(SequenceRules.ValidateTime(sequence, sequence.Messages[1]) != null, "Negative is a constraint");
sequence.Messages[1].TimeMs = long.MinValue;
Check(!SequenceRules.CanSetTime(sequence, sequence.Messages[0], 0) || SequenceRules.Validate(sequence) != null,
    "Extreme invalid neighbour never overflows");
sequence.Messages[1].TimeMs = 2000;
sequence.Messages[0].Text = "/y Une ligne\r\nUne autre\nEncore";
Check(MessageText.ForChat(sequence.Messages[0].Text) == "/y Une ligne Une autre Encore", "One chat message from textarea");
Check(SequenceRules.Validate(sequence) == null, "Textarea newlines allowed");
sequence.Messages[0].Text = new string('é', 251);
Check(SequenceRules.ValidateMessage(sequence, sequence.Messages[0])!.Contains("502/500"), "UTF8 size");
sequence.Messages[0].Text = "/y Bonjour";

var root = Path.Combine(Path.GetTempPath(), "ShowSequencer-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var pluginDir = Path.Combine(root, "ShowSequencer");
    var configPath = Path.Combine(root, "ShowSequencer.json");
    var legacyShow = new { Name = "Ancien", Sequences = show.Sequences };
    var original = JsonConvert.SerializeObject(new { Version = 1, Shows = new[] { legacyShow } },
        new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.Objects });
    File.WriteAllText(configPath, original);
    var store = new ShowStore(pluginDir);
    store.MigrateLegacy(configPath);
    Check(File.ReadAllText(configPath) == original, "Migration never overwrites general config itself");
    var loaded = store.Load();
    Check(loaded.Count == 1 && loaded[0].Name == "Ancien", "Legacy migration");
    var migratedId = loaded[0].Id;
    store.MigrateLegacy(configPath);
    Check(Directory.GetFiles(store.DirectoryPath, "*.json").Length == 1, "Migration retry idempotent");
    loaded = store.Load();
    Check(loaded[0].Id == migratedId, "Stable migration ID");

    var general = new Configuration { ShowFilesInitialized = true, Shows = loaded };
    var generalJson = JsonConvert.SerializeObject(general);
    using (var doc = JsonDocument.Parse(generalJson))
        Check(!doc.RootElement.TryGetProperty("Shows", out _) && doc.RootElement.GetProperty("ShowFilesInitialized").GetBoolean(),
            "Dalamud general config excludes show data");
    Check(!System.Text.Json.JsonSerializer.Serialize(general).Contains("Sequences"), "STJ general config excludes show data");

    var firstPath = Directory.GetFiles(store.DirectoryPath, "*.json").Single();
    loaded[0].Name = "Renommé ? / :";
    store.SaveAll(loaded);
    Check(Directory.GetFiles(store.DirectoryPath, "*.json").Single() == firstPath, "Rename retains file");
    Check(ShowStore.Read(firstPath).Name == loaded[0].Name, "Rename survives reload");

    // Invalid timing must survive save, export and import without being auto-corrected.
    loaded[0].Sequences[0].Messages[1].TimeMs = 1500;
    loaded[0].Sequences[0].Messages[0].Text = "/y Avant\nAprès";
    store.SaveAll(loaded);
    var exportPath = Path.Combine(root, "export.json");
    store.Export(ShowStore.Serialize(loaded[0]), exportPath);
    var imported = ShowStore.Read(exportPath);
    Check(imported.Sequences[0].Messages[1].TimeMs == 1500, "Constraint violation preserved in JSON");
    Check(imported.Sequences[0].Messages[0].Text.Contains('\n'), "Textarea formatting roundtrip");
    Check(!new SequenceRunner().Start(imported.Name, imported.Sequences[0]), "Imported invalid show cannot run");
    imported.Id = Guid.NewGuid();
    store.Save(imported);
    loaded.Add(imported);
    Check(Directory.GetFiles(store.DirectoryPath, "*.json").Length == 2, "Same-name import independent file");
    Check(ShowStore.SuggestedFileName(imported).IndexOfAny("<>:\"/\\|?*".ToCharArray()) < 0, "Export filename sanitized");
    Fails(() => store.Export(ShowStore.Serialize(imported), firstPath), "Export refuses internal working directory");

    store.SaveAll(loaded);
    Check(store.Load().Select(s => s.Id).SequenceEqual(loaded.Select(s => s.Id)), "Show list order survives reload");
    var brokenPath = Path.Combine(store.DirectoryPath, "broken.json");
    File.WriteAllText(brokenPath, "{broken");
    loaded = store.Load();
    Check(loaded.Count == 2 && store.Warnings.Count == 1, "Corrupt file reported, other shows loaded");
    loaded.RemoveAt(0);
    store.SaveAll(loaded);
    Check(Directory.GetFiles(store.DirectoryPath, "*.json").Length == 2, "Delete removes only known deleted show");
    Check(File.ReadAllText(brokenPath) == "{broken", "Corrupt file left untouched");
    Check(!Directory.GetFiles(store.DirectoryPath, "*.tmp").Any(), "No stray temporary files");

    // Unknown JSON/invalid shapes must not silently become empty imported shows.
    foreach (var bad in new[] { "{}", "null", "[]", "{\"Name\":null,\"Sequences\":[]}",
        "{\"Name\":\"X\",\"Sequences\":[{\"Name\":\"S\",\"Messages\":[{\"TimeMs\":0.5,\"Text\":\"x\"}]}]}" })
        Fails(() => ShowStore.Parse(bad), "Reject malformed import " + bad);
    File.WriteAllText(configPath, "{\"Shows\":[{}]}");
    Fails(() => new ShowStore(Path.Combine(root, "bad-migration")).MigrateLegacy(configPath), "Bad migration fails before general write");
    Check(File.ReadAllText(configPath) == "{\"Shows\":[{}]}", "Invalid legacy config retained");
}
finally { Directory.Delete(root, true); }
Console.WriteLine($"PASS: {count} checks (time syntax/constraints, textarea, migration, JSON persistence, import/export, corrupt-file preservation).");
