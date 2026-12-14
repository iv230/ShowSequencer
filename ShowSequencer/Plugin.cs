using System;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using ShowSequencer.Windows;

namespace ShowSequencer;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private const string CommandName = "/showsequencer";
    private readonly WindowSystem windowSystem = new("ShowSequencer");
    private readonly MainWindow mainWindow;
    public Configuration Configuration { get; }
    public SequenceRunner Runner { get; } = new();
    public ShowStore Store { get; }

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Store = new ShowStore(PluginInterface.ConfigDirectory.FullName);
        if (!Configuration.ShowFilesInitialized)
        {
            Store.MigrateLegacy(PluginInterface.ConfigFile.FullName);
            Configuration.Version = 2;
            Configuration.ShowFilesInitialized = true;
            // Old embedded shows are removed only after every show file was written.
            PluginInterface.SavePluginConfig(Configuration);
        }
        Configuration.Shows = Store.Load();
        mainWindow = new MainWindow(this);
        windowSystem.AddWindow(mainWindow);
        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Ouvrir ShowSequencer. /showsequencer stop arrête la lecture.",
        });
        Framework.Update += OnUpdate;
        PluginInterface.UiBuilder.Draw += windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleMainUi;
    }

    public void Save()
    {
        Store.SaveAll(Configuration.Shows);
    }

    public Show ImportShow(string path)
    {
        if (Runner.IsRunning) throw new InvalidOperationException("Arrêtez la lecture avant d'importer un show.");
        var show = ShowStore.Read(path);
        show.Id = Guid.NewGuid(); // Imports are independent; never overwrite another show by ID/name.
        show.Order = Configuration.Shows.Count;
        Store.Save(show);
        Configuration.Shows.Add(show);
        return show;
    }
    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase)) Runner.Stop();
        else ToggleMainUi();
    }
    public void ToggleMainUi() => mainWindow.Toggle();

    private void OnUpdate(IFramework framework)
    {
        try { Runner.Tick(ClientState.IsLoggedIn, SendChat); }
        catch (Exception ex) { Log.Error(ex, "ShowSequencer : erreur d'envoi."); }
    }

    private unsafe bool SendChat(string text)
    {
        if (!ClientState.IsLoggedIn) return false;
        var uiModule = UIModule.Instance();
        if (uiModule == null) return false;
        using var message = new Utf8String(MessageText.ForChat(text));
        uiModule->ProcessChatBoxEntry(&message);
        return true;
    }

    public void Dispose()
    {
        Runner.Stop();
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleMainUi;
        CommandManager.RemoveHandler(CommandName);
        windowSystem.RemoveAllWindows();
        mainWindow.Dispose();
    }
}
