using Stride.Core.Extensions;

namespace FloodForge.World;

public static class RecentFiles {
	public readonly static List<string> paths = [];
	public readonly static List<string> names = [];

	private static readonly List<string> displayNames = [];

	public static void Initialize() {
		string recentRegionsPath = "assets/recents.txt";
		if (!File.Exists(recentRegionsPath)) return;

		foreach (string path in File.ReadAllLines(recentRegionsPath)) {
			if (path.IsNullOrEmpty()) continue;
			if (!File.Exists(path)) continue;
			string fullPath = Path.GetFullPath(path);
			if (paths.Contains(fullPath))
				continue;
			
			paths.Add(fullPath);
			displayNames.Add(WorldParser.GetRegionDisplayName(path));
		}

		RebuildDisplayNames();
	}

	public static void AddPath(string path) {
		path = Path.GetFullPath(path);
		int i = paths.FindIndex(x => x.Equals(path, StringComparison.InvariantCultureIgnoreCase));
		string? name = null;
		if (i != -1) {
			paths.RemoveAt(i);
			name = displayNames[i];
			displayNames.RemoveAt(i);
		}
		name = WorldParser.GetRegionDisplayName(path);
		paths.Insert(0, path);
		displayNames.Insert(0, name);
		RebuildDisplayNames();
		File.WriteAllText("assets/recents.txt", string.Join('\n', paths));
	}

	private static void RebuildDisplayNames() {
		names.Clear();
		List<string> baseLabels = [];

		for (int i = 0; i < paths.Count; i++) {
			string fileName = Path.GetFileNameWithoutExtension(paths[i]);
			string regionName = displayNames[i];

			if (regionName.IsNullOrEmpty()) {
				baseLabels.Add(fileName);
			}
			else {
				string acronym = fileName["world_".Length..];
				baseLabels.Add($"{regionName} ({acronym.ToUpperInvariant()})");
			}
		}

		for (int i = 0; i < paths.Count; i++) {
			string label = baseLabels[i];
			bool isDuplicate = baseLabels.Count(x => x.Equals(label, StringComparison.OrdinalIgnoreCase)) > 1;
			names.Add(isDuplicate ? $"{label} - {GetSourceFolder(paths[i])}" : label);
		}
	}

	private static string GetSourceFolder(string worldPath) {
		string? dir = PathUtil.Parent(worldPath);

		int depth = 0;
		while (!dir.IsNullOrEmpty() && depth < 10) {
			if (Path.GetFileName(dir).Equals("world", StringComparison.OrdinalIgnoreCase)) {
				string? parent = PathUtil.Parent(dir);
				if (parent.IsNullOrEmpty())
					break;

				if (Path.GetFileName(parent).Equals("modify", StringComparison.OrdinalIgnoreCase)) {
					parent = PathUtil.Parent(parent);
				}

				if (!parent.IsNullOrEmpty()) {
					string folderName = Path.GetFileName(parent);
					return folderName.Equals("StreamingAssets", StringComparison.OrdinalIgnoreCase) ? "Vanilla" : folderName;
				}
			}

			dir = Path.GetFullPath(PathUtil.Parent(dir));
			depth++;
		}

		return Path.GetFileName(PathUtil.Parent(worldPath, 2)) ?? "";
	}
}