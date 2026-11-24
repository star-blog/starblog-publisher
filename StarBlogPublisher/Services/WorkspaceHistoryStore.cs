using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StarBlogPublisher.Services;

public sealed record WorkspaceLayout(bool SidebarOpen = true, bool TasksOpen = false, bool InspectorOpen = true, double InspectorWidth = 300,
    double SidebarWidth = 240, bool OpenedExpanded = true, bool RecentExpanded = false, bool OutlineExpanded = true);
public sealed record WorkspaceHistory(string[] RecentFiles, string[] OpenFiles, string? ActiveFile, WorkspaceLayout? Layout = null);

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(WorkspaceHistory))]
[JsonSerializable(typeof(WorkspaceLayout))]
internal partial class WorkspaceHistoryJson : JsonSerializerContext;

public sealed class WorkspaceHistoryStore(string path) {
    public WorkspaceHistory Load() {
        try {
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllText(path), WorkspaceHistoryJson.Default.WorkspaceHistory) ?? new([], [], null)
                : new([], [], null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            return new([], [], null);
        }
    }

    public void Save(WorkspaceHistory history) {
        var temporaryPath = path + ".tmp";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(history, WorkspaceHistoryJson.Default.WorkspaceHistory));
            File.Move(temporaryPath, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            GuiHost.ToastWarning("工作区记录未保存", ex.Message);
        }
    }
}
