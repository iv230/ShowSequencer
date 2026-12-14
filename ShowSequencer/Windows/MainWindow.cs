using System;
using System.Collections.Generic;
using System.Numerics;
using System.IO;
using System.Runtime.CompilerServices;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace ShowSequencer.Windows;

public sealed class MainWindow : Window, IDisposable
{
    private readonly ConditionalWeakTable<Message, WrappedField> fields = new();
    private readonly Plugin plugin;
    private readonly FileDialogManager fileDialogs = new();
    private string? pendingExportJson;
    private string? pendingExportPath;
    private bool requestExportConfirmation;
    private int editShow = -1;
    private int editSequence = -1;
    private int launchShow = -1;
    private string notice = "";
    private string newShowName = "";
    private string newSequenceName = "";
    private readonly Dictionary<Message, string> timeInputs = new();
    private readonly Dictionary<Message, string> timeErrors = new();

    public MainWindow(Plugin plugin) : base("ShowSequencer###ShowSequencer")
    {
        this.plugin = plugin;
        Size = new Vector2(920, 720);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(650, 600),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void Draw()
    {
        var runner = plugin.Runner;
        if (runner.IsRunning)
        {
            ImGui.TextUnformatted($"En cours : {runner.ActiveName}");
            ImGui.TextUnformatted(MessageTime.Format(runner.ElapsedMs));
            if (ImGui.Button("Arrêter la séquence")) runner.Stop();
            ImGui.SameLine();
            ImGui.TextUnformatted($"{runner.SentCount}/{runner.TotalCount}");
        }
        ImGui.TextWrapped(runner.Status);
        ImGui.Separator();
        if (ImGui.BeginTabBar("Views"))
        {
            if (ImGui.BeginTabItem("Édition"))
            {
                // Editing is disabled during playback; runner also owns a snapshot.
                ImGui.BeginDisabled(runner.IsRunning);
                DrawEditor();
                ImGui.EndDisabled();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Lancement"))
            {
                CommitPendingTimes();
                DrawLauncher();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
        if (notice.Length > 0) ImGui.TextWrapped(notice);
        if (plugin.Store.Warnings.Count > 0)
            ImGui.TextWrapped("Fichiers non chargés (laissés intacts) : " + string.Join(" ; ", plugin.Store.Warnings));
        fileDialogs.Draw();
        DrawExportConfirmation();
    }

    private void DrawEditor()
    {
        var shows = plugin.Configuration.Shows;
        // Creation has its own draft; selecting another object never reuses its input ID.
        if (ImGui.BeginTable("ShowAndSequenceLists", 2, ImGuiTableFlags.Resizable))
        {
            ImGui.TableSetupColumn("Shows");
            ImGui.TableSetupColumn("Séquences");
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted("Shows");
            ImGui.SetNextItemWidth(-1);
            ImGui.InputText("##newShowName", ref newShowName, 160);
            ImGui.BeginDisabled(string.IsNullOrWhiteSpace(newShowName));
            if (ImGui.Button("Créer le show"))
            {
                CommitPendingTimes();
                shows.Add(new Show { Name = newShowName.Trim() });
                editShow = shows.Count - 1;
                editSequence = -1;
                newShowName = "";
                newSequenceName = "";
                timeInputs.Clear(); timeErrors.Clear();
                Save();
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Importer un show…")) OpenImport();
            if (ImGui.BeginTable("Shows", 1, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                ImGuiTableFlags.ScrollY, new Vector2(0, 120)))
            {
                for (var i = 0; i < shows.Count; i++)
                {
                    ImGui.PushID(RuntimeHelpers.GetHashCode(shows[i]));
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    if (ImGui.Selectable(shows[i].Name + "###selectShow", editShow == i))
                    {
                        if (editShow != i)
                        {
                            CommitPendingTimes();
                            editShow = i;
                            editSequence = -1;
                            newSequenceName = "";
                            timeInputs.Clear(); timeErrors.Clear();
                        }
                    }
                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
            ImGui.TableNextColumn();
            ImGui.TextUnformatted("Séquences du show sélectionné");
            if (editShow >= 0 && editShow < shows.Count)
            {
                var selectedShow = shows[editShow];
                ImGui.PushID(RuntimeHelpers.GetHashCode(selectedShow));
                ImGui.SetNextItemWidth(-1);
                ImGui.InputText("##newSequenceName", ref newSequenceName, 160);
                ImGui.BeginDisabled(string.IsNullOrWhiteSpace(newSequenceName));
                if (ImGui.Button("Créer la séquence"))
                {
                    CommitPendingTimes();
                    selectedShow.Sequences.Add(new Sequence { Name = newSequenceName.Trim() });
                    editSequence = selectedShow.Sequences.Count - 1;
                    newSequenceName = "";
                    timeInputs.Clear(); timeErrors.Clear();
                    Save();
                }
                ImGui.EndDisabled();
                if (ImGui.BeginTable("Sequences", 1, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                    ImGuiTableFlags.ScrollY, new Vector2(0, 120)))
                {
                    for (var i = 0; i < selectedShow.Sequences.Count; i++)
                    {
                        ImGui.PushID(RuntimeHelpers.GetHashCode(selectedShow.Sequences[i]));
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        if (ImGui.Selectable(selectedShow.Sequences[i].Name + "###selectSequence", editSequence == i))
                        { CommitPendingTimes(); editSequence = i; timeInputs.Clear(); timeErrors.Clear(); }
                        ImGui.PopID();
                    }
                    ImGui.EndTable();
                }
                ImGui.PopID();
            }
            else ImGui.TextUnformatted("Sélectionnez ou créez un show.");
            ImGui.EndTable();
        }
        if (editShow < 0 || editShow >= shows.Count) return;
        var show = shows[editShow];
        ImGui.PushID(RuntimeHelpers.GetHashCode(show));
        var name = show.Name;
        ImGui.SetNextItemWidth(260);
        if (ImGui.InputText("Renommer le show##renameShow", ref name, 160)) { show.Name = name; Save(); }
        ImGui.SameLine();
        if (ImGui.Button("Supprimer le show")) ImGui.OpenPopup("DeleteShow");
        if (ConfirmDelete("DeleteShow", "Supprimer ce show et toutes ses séquences ?"))
        {
            shows.RemoveAt(editShow);
            editShow = -1;
            editSequence = -1;
            launchShow = -1;
            newSequenceName = "";
            timeInputs.Clear(); timeErrors.Clear();
            Save();
            ImGui.PopID();
            return;
        }
        ImGui.SameLine();
        if (ImGui.Button("Exporter le show…")) OpenExport(show);
        if (editSequence < 0 || editSequence >= show.Sequences.Count)
        { ImGui.PopID(); return; }
        var sequence = show.Sequences[editSequence];
        ImGui.PushID(RuntimeHelpers.GetHashCode(sequence));
        name = sequence.Name;
        ImGui.SetNextItemWidth(260);
        if (ImGui.InputText("Renommer la séquence##renameSequence", ref name, 160)) { sequence.Name = name; Save(); }
        ImGui.SameLine();
        if (ImGui.Button("Supprimer la séquence")) ImGui.OpenPopup("DeleteSequence");
        if (ConfirmDelete("DeleteSequence", "Supprimer cette séquence et ses messages ?"))
        {
            show.Sequences.RemoveAt(editSequence);
            editSequence = -1;
            timeInputs.Clear(); timeErrors.Clear();
            Save();
            ImGui.PopID();
            ImGui.PopID();
            return;
        }
        if (ImGui.Button("Trier par temps"))
        {
            sequence.Messages.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
            Save();
        }
        var error = SequenceRules.Validate(sequence);
        if (error != null) ImGui.TextWrapped(error);
        // One scrollable table, one message per row, without opening per-message dialogs.
        if (ImGui.BeginTable("Messages", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
            ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY, new Vector2(0, -55)))
        {
            ImGui.TableSetupColumn("N°", ImGuiTableColumnFlags.WidthFixed, 35);
            ImGui.TableSetupColumn("Temps (min:s)", ImGuiTableColumnFlags.WidthFixed, 130);
            ImGui.TableSetupColumn("Texte / commande", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, 115);
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableHeadersRow();
            var remove = -1;
            var moveFrom = -1;
            var moveTo = -1;
            var add = false;
            for (var i = 0; i < sequence.Messages.Count; i++)
            {
                var message = sequence.Messages[i];
                ImGui.PushID(RuntimeHelpers.GetHashCode(message));
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted((i + 1).ToString());
                ImGui.TableNextColumn();
                if (!timeInputs.TryGetValue(message, out var input))
                    input = MessageTime.Format(message.TimeMs);
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputText("##time", ref input, 24))
                    timeInputs[message] = input;
                // Commit the complete entry, so typing a colon or a decimal never
                // saves an intermediate timestamp or breaks the current interval.
                if (ImGui.IsItemDeactivatedAfterEdit())
                {
                    CommitTime(sequence, message, input);
                }
                ImGui.TableNextColumn();
                if (fields.GetValue(message, static _ => new WrappedField()).Draw(message)) Save();
                ImGui.PushTextWrapPos(0);
                var messageError = SequenceRules.ValidateMessage(sequence, message);
                if (messageError != null)
                    ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), messageError);
                if (timeErrors.TryGetValue(message, out var timeError))
                    ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), timeError);
                ImGui.PopTextWrapPos();
                ImGui.TableNextColumn();
                ImGui.BeginDisabled(i == 0);
                if (ImGuiComponents.IconButton(FontAwesomeIcon.ArrowUp)) { moveFrom = i; moveTo = i - 1; }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Monter le message (les horaires des lignes sont conservés)");
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.BeginDisabled(i == sequence.Messages.Count - 1);
                if (ImGuiComponents.IconButton(FontAwesomeIcon.ArrowDown)) { moveFrom = i; moveTo = i + 1; }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Descendre le message (les horaires des lignes sont conservés)");
                ImGui.EndDisabled();
                ImGui.SameLine();
                if (ImGuiComponents.IconButton(FontAwesomeIcon.Trash)) remove = i;
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Supprimer ce message");
                ImGui.PopID();
            }
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            add = ImGui.Button("+ Ajouter un message");
            ImGui.EndTable();
            if (remove >= 0)
            {
                timeInputs.Remove(sequence.Messages[remove]);
                timeErrors.Remove(sequence.Messages[remove]);
                sequence.Messages.RemoveAt(remove);
                Save();
            }
            else if (moveFrom >= 0)
            {
                // Keep the row's timing slot, move the message content. Otherwise
                // the runner's chronological sort would undo the visible reorder.
                var from = sequence.Messages[moveFrom];
                var to = sequence.Messages[moveTo];
                (from.TimeMs, to.TimeMs) = (to.TimeMs, from.TimeMs);
                (sequence.Messages[moveFrom], sequence.Messages[moveTo]) = (to, from);
                timeInputs.Remove(from);
                timeInputs.Remove(to);
                timeErrors.Remove(from);
                timeErrors.Remove(to);
                Save();
            }
            else if (add)
            {
                long time = 0;
                foreach (var message in sequence.Messages)
                    time = Math.Max(time, message.TimeMs > SequenceRules.MaximumTimeMs - 5000
                        ? SequenceRules.MaximumTimeMs + 1 : message.TimeMs + 5000);
                if (time <= SequenceRules.MaximumTimeMs)
                {
                    sequence.Messages.Add(new Message { TimeMs = time });
                    Save();
                }
                else notice = "Durée maximale atteinte.";
            }
        }
        ImGui.PopID();
        ImGui.PopID();
    }

    private void CommitTime(Sequence sequence, Message message, string input)
    {
        if (!MessageTime.TryParse(input, out var ms))
            timeErrors[message] = "Syntaxe refusée : utilisez 1:17.547 ou 0.13. Ancien temps conservé.";
        else
        {
            // Store syntax-valid values even when timing constraints fail.
            message.TimeMs = ms;
            timeErrors.Remove(message);
            Save();
        }
        timeInputs[message] = MessageTime.Format(message.TimeMs);
    }

    private void CommitPendingTimes()
    {
        foreach (var show in plugin.Configuration.Shows)
        foreach (var sequence in show.Sequences)
        foreach (var message in sequence.Messages)
            if (timeInputs.TryGetValue(message, out var input) && input != MessageTime.Format(message.TimeMs))
                CommitTime(sequence, message, input);
    }

    private void OpenImport()
    {
        fileDialogs.OpenFileDialog("Importer un show", ".json", (bool accepted, string path) =>
        {
            if (!accepted) return;
            try
            {
                CommitPendingTimes();
                var show = plugin.ImportShow(path);
                editShow = plugin.Configuration.Shows.IndexOf(show);
                editSequence = -1;
                newSequenceName = "";
                timeInputs.Clear(); timeErrors.Clear();
                notice = $"Show importé : {show.Name}.";
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "Échec de l'import du show.");
                notice = "Import impossible : " + ex.Message;
            }
        });
    }

    private void OpenExport(Show show)
    {
        CommitPendingTimes();
        var snapshot = ShowStore.Serialize(show);
        fileDialogs.SaveFileDialog("Exporter le show", ".json", ShowStore.SuggestedFileName(show), ".json",
            (accepted, path) =>
            {
                if (!accepted) return;
                if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path += ".json";
                if (File.Exists(path))
                {
                    pendingExportJson = snapshot;
                    pendingExportPath = path;
                    requestExportConfirmation = true;
                }
                else ExportTo(snapshot, path);
            });
    }

    private void DrawExportConfirmation()
    {
        if (requestExportConfirmation)
        {
            ImGui.OpenPopup("OverwriteExport");
            requestExportConfirmation = false;
        }
        if (!ImGui.BeginPopup("OverwriteExport")) return;
        ImGui.TextWrapped("Le fichier existe déjà. Le remplacer ?");
        ImGui.TextWrapped(pendingExportPath ?? "");
        if (ImGui.Button("Remplacer"))
        {
            if (pendingExportJson != null && pendingExportPath != null)
                ExportTo(pendingExportJson, pendingExportPath);
            pendingExportJson = null; pendingExportPath = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Annuler"))
        {
            pendingExportJson = null; pendingExportPath = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private void ExportTo(string json, string path)
    {
        try
        {
            if (string.Equals(Path.GetFullPath(path), Plugin.PluginInterface.ConfigFile.FullName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choisissez un autre fichier que la configuration générale du plugin.");
            plugin.Store.Export(json, path);
            notice = "Show exporté : " + Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Échec de l'export du show.");
            notice = "Export impossible : " + ex.Message;
        }
    }

    private void DrawLauncher()
    {
        ChooseShow("Show##launch", ref launchShow);
        var shows = plugin.Configuration.Shows;
        if (launchShow < 0 || launchShow >= shows.Count) return;
        var show = shows[launchShow];
        if (!Plugin.ClientState.IsLoggedIn) ImGui.TextUnformatted("Connectez un personnage pour lancer une séquence.");
        if (show.Sequences.Count == 0) ImGui.TextUnformatted("Ce show ne contient aucune séquence.");
        if (ImGui.BeginTable("LaunchList", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders |
            ImGuiTableFlags.ScrollY, new Vector2(0, -45)))
        {
            ImGui.TableSetupColumn("Séquence", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Messages", ImGuiTableColumnFlags.WidthFixed, 90);
            ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableHeadersRow();
            for (var i = 0; i < show.Sequences.Count; i++)
            {
                var sequence = show.Sequences[i];
                var error = SequenceRules.Validate(sequence);
                ImGui.PushID(i);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(sequence.Name);
                if (error != null) ImGui.TextWrapped(error);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(sequence.Messages.Count.ToString());
                ImGui.TableNextColumn();
                ImGui.BeginDisabled(plugin.Runner.IsRunning || !Plugin.ClientState.IsLoggedIn || error != null);
                if (ImGui.Button("Lancer")) plugin.Runner.Start(show.Name, sequence);
                ImGui.EndDisabled();
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
    }

    private bool ChooseShow(string label, ref int selected)
    {
        var shows = plugin.Configuration.Shows;
        var changed = false;
        var preview = selected >= 0 && selected < shows.Count ? shows[selected].Name : "Choisir un show";
        ImGui.SetNextItemWidth(300);
        if (ImGui.BeginCombo(label, preview))
        {
            for (var i = 0; i < shows.Count; i++)
            {
                ImGui.PushID(i);
                if (ImGui.Selectable(shows[i].Name, selected == i)) { selected = i; changed = true; }
                ImGui.PopID();
            }
            ImGui.EndCombo();
        }
        return changed;
    }

    private static bool ConfirmDelete(string id, string question)
    {
        var confirmed = false;
        if (ImGui.BeginPopup(id))
        {
            ImGui.TextUnformatted(question);
            if (ImGui.Button("Supprimer définitivement")) { confirmed = true; ImGui.CloseCurrentPopup(); }
            ImGui.SameLine();
            if (ImGui.Button("Annuler")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        return confirmed;
    }

    private void Save()
    {
        try { plugin.Save(); notice = "Modifications enregistrées."; }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Impossible d'enregistrer ShowSequencer.");
            notice = "Échec de sauvegarde : modifications conservées en mémoire uniquement. Voir /xllog.";
        }
    }
    public override void OnClose() => CommitPendingTimes();
    public void Dispose()
    {
        CommitPendingTimes();
        fileDialogs.Reset();
    }
}
