using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

internal sealed class WorkspaceFilter
{
    static readonly HashSet<string> LocalFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "node_modules", ".pnpm-store", ".idea", ".vs", ".local", ".archify", ".cache",
        ".venv", "__pycache__", ".pytest_cache", ".mypy_cache", ".next", ".nuxt"
    };
    static readonly HashSet<string> MaterialExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".md", ".txt", ".json", ".csv", ".xlsx", ".sha256", ".zip", ".pdf",
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".wav", ".mp3", ".mp4",
        ".atlas", ".skel", ".plist", ".fnt", ".ttf"
    };

    readonly Dictionary<string, object> visibility;
    readonly string[] materialFolders;

    public static string[] ReadMaterials(string profile)
    {
        string file = Path.Combine(profile, "review-materials.txt");
        return File.Exists(file) ? File.ReadLines(file).Where(line => !String.IsNullOrWhiteSpace(line))
            .Select(line => line.Trim().Replace('\\', '/').TrimEnd('/') + "/").ToArray() : new string[0];
    }

    public WorkspaceFilter(Dictionary<string, object> request, string[] materialFolders)
    {
        this.materialFolders = materialFolders;
        object preferences;
        if (request.TryGetValue("visibility", out preferences))
            visibility = (Dictionary<string, object>)preferences;
    }

    public bool Hidden(string path, bool untracked)
    {
        object show;
        if (visibility != null && visibility.TryGetValue(path, out show)) return !(bool)show;
        if (!untracked) return false;
        string[] parts = path.Split('/');
        for (int i = 0; i < parts.Length - 1; i++)
            if (LocalFolders.Contains(parts[i])) return true;
        return materialFolders.Length > 0 && MaterialExtensions.Contains(Path.GetExtension(path)) &&
            materialFolders.Any(folder => path.StartsWith(folder, StringComparison.Ordinal));
    }
}
