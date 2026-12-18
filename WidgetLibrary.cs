using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Island;

public partial class MainWindow
{
    static SavedOpenUiItem Snapshot(OpenUiStageWindow window)
    {
        if (window.IsGenerating || string.IsNullOrWhiteSpace(window.CurrentCode))
            throw new InvalidOperationException("Wait for the widget to finish loading.");
        return new SavedOpenUiItem
        {
            id = window.LibraryId ?? Guid.NewGuid().ToString("N"),
            title = window.CurrentTitle, code = window.CurrentCode, model = window.CurrentModel,
            theme = window.CurrentTheme, pinned = window.IsPinned, workspaceId = window.WorkspaceId,
            left = window.Left, top = window.Top, width = window.Width, height = window.ExpandedHeight,
            manualSize = window.ManualSize, state = window.WidgetState.DeepClone().AsObject()
        };
    }

    void SyncLibrary(List<SavedOpenUiItem> items)
    {
        foreach (var window in _openUiWidgets) window.SendSavedList(items);
    }

    void SaveCreationAndNotify(OpenUiStageWindow target, string title, string code, string size,
        string model, string? theme = null, bool? pinned = null)
    {
        var item = Snapshot(target);
        item.title = title;
        item.code = code;
        item.size = size;
        item.theme = theme ?? target.CurrentTheme;
        item.pinned = pinned ?? target.IsPinned;
        item.model = model;
        var list = OpenUiLibraryStore.Save(item);
        target.LibraryId = item.id;
        SyncLibrary(list);
        target.SendToast("Widget saved");
        SaveOpenUiToNotes(OpenUiLibraryStore.StripSecrets(title), OpenUiLibraryStore.StripSecrets(code));
    }

    void ChangeWidgetPin(OpenUiStageWindow window, bool pinned)
    {
        var item = Snapshot(window);
        item.pinned = pinned;
        var items = OpenUiLibraryStore.Save(item);
        window.LibraryId = item.id;
        window.SetPinned(pinned);
        window.SetDesktopVisible(_desktopVisible);
        if (pinned) ShowToast("Saved to desktop · Win+D to view", Colors.White);
        else window.SendToast("Floating above apps");
        SyncLibrary(items);
    }

    void ConnectLibrary(OpenUiStageWindow window)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        bool dirty = false;
        void Schedule()
        {
            if (!window.IsPinned || window.IsGenerating || timer.IsEnabled) return;
            dirty = true;
            timer.Start();
        }
        void Flush()
        {
            timer.Stop();
            if (!dirty || !window.IsPinned || window.IsGenerating || window.LibraryId == null) return;
            dirty = false;
            try { OpenUiLibraryStore.Save(Snapshot(window)); }
            catch (Exception ex) { window.SendToast("Save failed · " + ex.Message); }
        }
        timer.Tick += (_, _) => Flush();
        window.WidgetDataUpdated += Schedule;
        window.LocationChanged += (_, _) => Schedule();
        window.SizeChanged += (_, _) => Schedule();
        window.Closed += (_, _) => Flush();
        window.SaveCreationRequested += (title, code, size, model, theme, pin) =>
        {
            try { SaveCreationAndNotify(window, title, code, size, model, theme, pin); }
            catch (Exception ex) { window.SendToast("Save failed · " + ex.Message); }
        };
        window.PinChanged += (_, pin) =>
        {
            try { ChangeWidgetPin(window, pin); }
            catch (Exception ex) { window.SendToast("Pin failed · " + ex.Message); }
        };
        window.LibraryCommand += async (action, id, name) =>
        {
            try { await HandleLibraryCommand(window, action, id, name.Trim()); }
            catch (Exception ex) { window.SendToast(ex.Message); }
        };
        window.DeleteSavedRequested += id =>
        {
            try
            {
                var items = OpenUiLibraryStore.Delete(id);
                foreach (var active in _openUiWidgets.Where(w => w.LibraryId == id))
                {
                    active.LibraryId = null;
                    active.SetPinned(false);
                }
                SyncLibrary(items);
            }
            catch (Exception ex) { window.SendToast(ex.Message); }
        };
    }

    void SaveWorkspace(OpenUiStageWindow window, string name)
    {
        var members = _openUiWidgets.Where(w => w.WorkspaceId == window.WorkspaceId)
            .Where(w => w.IsGenerating || !string.IsNullOrWhiteSpace(w.CurrentCode)).Select(Snapshot).ToList();
        if (members.Count == 0) throw new InvalidOperationException("Open a widget first.");
        var item = new SavedOpenUiItem
        {
            id = Guid.NewGuid().ToString("N"), members = members, size = "workspace",
            title = string.IsNullOrWhiteSpace(name) ? window.CurrentTitle + " workspace" : name,
            model = $"{members.Count} widgets"
        };
        SyncLibrary(OpenUiLibraryStore.Save(item));
        window.SendToast("Workspace saved");
    }

    async Task HandleLibraryCommand(OpenUiStageWindow window, string action, string id, string name)
    {
        if (action == "save_workspace")
        {
            SaveWorkspace(window, name);
            return;
        }
        if (action == "import")
        {
            var picker = new OpenFileDialog { Filter = "Island widget or workspace|*.island.json" };
            if (picker.ShowDialog(window) != true) return;
            var file = new FileInfo(picker.FileName);
            if (file.Length > 8 * 1024 * 1024) throw new InvalidDataException("Maximum import size is 8 MB.");
            var doc = JsonSerializer.Deserialize<OpenUiLibraryDoc>(File.ReadAllText(file.FullName));
            if (doc?.version != 2 || doc.items is not [ { } imported ])
                throw new InvalidDataException("Unsupported Island file.");
            var members = imported.members ?? [imported];
            if (members.Count is < 1 or > 24 || members.Any(m => m == null ||
                m.members != null || string.IsNullOrWhiteSpace(m.code) || !m.code.Contains("root") ||
                m.code.Contains("InteractiveCanvas", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Import supports declarative widgets only, up to 24 per workspace.");
            imported.id = Guid.NewGuid().ToString("N");
            imported.pinned = false;
            foreach (var member in members) member.pinned = false;
            SyncLibrary(OpenUiLibraryStore.Save(imported));
            window.SendToast("Imported into library");
            return;
        }
        var item = OpenUiLibraryStore.Load().Find(entry => entry.id == id);
        if (item == null) throw new InvalidOperationException("Saved item unavailable.");
        switch (action)
        {
            case "open":
                var group = Guid.NewGuid().ToString("N");
                foreach (var member in item.members ?? [item])
                    await OpenLibraryWidget(member, group, false);
                if (string.IsNullOrWhiteSpace(window.CurrentCode)) CloseWidget(window);
                break;
            case "rename" when name.Length is > 0 and <= 80:
                item.title = name;
                SyncLibrary(OpenUiLibraryStore.Save(item));
                foreach (var active in _openUiWidgets.Where(w => w.LibraryId == id)) active.RenameWidget(name);
                break;
            case "export":
                var save = new SaveFileDialog { Filter = "Island workspace|*.island.json", FileName = "Workspace.island.json" };
                if (save.ShowDialog(window) != true) return;
                var json = JsonSerializer.Serialize(new OpenUiLibraryDoc { items = [item] });
                File.WriteAllText(save.FileName, OpenUiLibraryStore.StripSecrets(json));
                window.SendToast("Exported");
                break;
        }
    }

    async Task OpenLibraryWidget(SavedOpenUiItem item, string group, bool restorePin)
    {
        var wa = SystemParameters.WorkArea;
        var window = await CreateOrGetWidgetAsync(Math.Clamp(item.width ?? 360, 240, wa.Width - 32),
            Math.Clamp(item.height ?? 280, 120, wa.Height - 70), false, desktopPin: restorePin);
        window.ManualSize = item.manualSize;
        if (item.left.HasValue) window.Left = item.left.Value;
        if (item.top.HasValue) window.Top = item.top.Value;
        window.KeepOnScreen();
        window.SendWorkspaceContext(group, item.state?["workspace"] as JsonObject);
        window.RestoreState(item.state);
        if (restorePin)
        {
            window.LibraryId = item.id;
            window.SetDesktopVisible(_desktopVisible);
        }
        window.SendRender(item.title, item.code, false, item.model, "", theme: item.theme);
    }

    async Task RestorePinnedWidgetsAsync()
    {
        try
        {
            foreach (var item in OpenUiLibraryStore.Load().Where(x => x.pinned && !string.IsNullOrWhiteSpace(x.code)))
                await OpenLibraryWidget(item, item.workspaceId, true);
        }
        catch (Exception ex) { ShowToast("Restore failed · " + ex.Message, Colors.Orange); }
    }
}
