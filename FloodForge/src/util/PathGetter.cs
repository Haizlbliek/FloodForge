using FloodForge.World;

namespace FloodForge.Utils;

public class PathGetter {
	private readonly Dictionary<string, string> files = new Dictionary<string, string>(StringComparer.InvariantCultureIgnoreCase);
	private readonly string folderPath;

	public Region.RoomFileCasing DetectedCasing { get; private set; } = Region.RoomFileCasing.Unknown;

	public PathGetter(string folderPath) {
		this.folderPath = folderPath;
		this.Refresh();
	}

	public string? Get(string fileNameWithoutExtension) {
		return this.files.TryGetValue(fileNameWithoutExtension, out string? file) ? file : null;
	}

	public void Refresh() {
		this.files.Clear();
		int upperCount = 0;
		int lowerCount = 0;
		int unknownCount = 0;

		foreach (string file in Directory.EnumerateFiles(this.folderPath)) {
			string fileName = Path.GetFileNameWithoutExtension(file);
			this.files.Add(fileName, file);

			bool hasUpper = false;
			bool hasLower = false;

			foreach (char c in fileName) {
				if (char.IsUpper(c)) hasUpper = true;
				else if (char.IsLower(c)) hasLower = true;

				if (hasUpper && hasLower) break;
			}

			if (hasUpper == hasLower) unknownCount++;
			else if (hasUpper) upperCount++;
			else lowerCount++;
		}

		if (unknownCount >= upperCount && unknownCount >= lowerCount) {
			this.DetectedCasing = Region.RoomFileCasing.Unknown;
		}
		else if (upperCount >= lowerCount) {
			this.DetectedCasing = Region.RoomFileCasing.Upper;
		}
		else {
			this.DetectedCasing = Region.RoomFileCasing.Lower;
		}
	}
}
