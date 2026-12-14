using System;
using System.Diagnostics;
using System.Linq;

namespace ShowSequencer;

// Tick is called exclusively from IFramework.Update. No timer or background task.
public sealed class SequenceRunner
{
    private readonly Stopwatch clock = new();
    private Message[] messages = Array.Empty<Message>();
    private int next;
    private long? lastSentMs;
    public bool IsRunning { get; private set; }
    public string Status { get; private set; } = "Aucune séquence en cours.";
    public string ActiveName { get; private set; } = "";
    public int SentCount => next;
    public int TotalCount => messages.Length;
    public long ElapsedMs => clock.ElapsedMilliseconds;

    public bool Start(string showName, Sequence sequence)
    {
        if (IsRunning) return false;
        var error = SequenceRules.Validate(sequence);
        if (error != null) { Status = error; return false; }
        // Snapshot prevents edits from changing an already running show.
        messages = sequence.Messages.OrderBy(m => m.TimeMs)
            .Select(m => new Message { TimeMs = m.TimeMs, Text = m.Text }).ToArray();
        next = 0;
        lastSentMs = null;
        ActiveName = $"{showName} / {sequence.Name}";
        IsRunning = true;
        Status = "Lecture en cours.";
        clock.Restart();
        return true;
    }

    public void Stop(string reason = "Séquence arrêtée.")
    {
        IsRunning = false;
        clock.Stop();
        Status = reason;
    }

    public void Tick(bool loggedIn, Func<string, bool> send)
    {
        if (!IsRunning) return;
        if (!loggedIn) { Stop("Lecture arrêtée : personnage déconnecté."); return; }
        var now = clock.ElapsedMilliseconds;
        if (now < messages[next].TimeMs) return;
        // After a delayed frame, never send overdue messages as a burst.
        if (lastSentMs.HasValue && now - lastSentMs.Value < SequenceRules.MinimumIntervalMs) return;
        try
        {
            if (!send(messages[next].Text))
            {
                Stop("Lecture arrêtée : chat indisponible. Aucun nouvel essai automatique.");
                return;
            }
        }
        catch
        {
            Stop("Erreur d'envoi. Lecture arrêtée ; voir /xllog.");
            throw;
        }
        lastSentMs = clock.ElapsedMilliseconds;
        next++;
        if (next == messages.Length) Stop("Séquence terminée (commandes transmises au client).");
    }
}
