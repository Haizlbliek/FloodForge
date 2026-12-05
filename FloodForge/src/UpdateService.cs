using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FloodForge.Popups;

namespace FloodForge;

public static class UpdateService {
	private static DateTime? nightlyBuildDate;
	public static AppVersion Version { get; private set; }
	public static bool Nightly => nightlyBuildDate != null;

	public static UpdateStatus Status { get; private set; } = UpdateStatus.Searching;
	private static string? updatePath;
	private static string? updateChecksum;

	public static bool Finished => Status == UpdateStatus.Failed || Status == UpdateStatus.Available || Status == UpdateStatus.Unavailable;

	public enum UpdateStatus {
		Searching,
		Failed,
		Available,
		Unavailable,
	}

	private class FailedException : Exception {}

	private static readonly HttpClient client = new HttpClient(new HttpClientHandler()) {
		DefaultRequestHeaders = { { "User-Agent", "FloodForge-Updater" } }
	};

	public static void Initialize() {
		if (File.Exists("assets/nightly.txt") && DateTime.TryParse(File.ReadAllText("assets/nightly.txt").Trim(), out DateTime date)) {
			nightlyBuildDate = date;
		}
		Version = new AppVersion(File.ReadAllText("assets/version.txt"));

		if (!Settings.DisableUpdater) {
			Retry();
		}
	}

	private static async Task CheckForUpdates() {
		string currentUrl = nightlyBuildDate == null
			? "https://api.github.com/repos/Haizlbliek/FloodForge/releases/latest"
			: "https://api.github.com/repos/Haizlbliek/FloodForge/releases/tags/nightly";

		using Stream currentResponse = await client.GetStreamAsync(currentUrl);
		JsonNode? currentNode = await JsonNode.ParseAsync(currentResponse) ?? throw new FailedException();

		bool currentAvailable = false;
		if (nightlyBuildDate == null) {
			string? value = (string?)currentNode["tag_name"] ?? throw new FailedException();
			AppVersion latest = new AppVersion(value);
			currentAvailable = Version < latest;
		}
		else {
			string? body = currentNode["body"]?.ToString().Replace("BUILD_DATE: ", "").Trim();
			if (body == null || !DateTime.TryParse(body, out DateTime date))
				throw new FailedException();

			currentAvailable = nightlyBuildDate < date;
		}

		if (currentAvailable) {
			(string? downloadUrl, string? checksum) = ParseAssetData(currentNode);
			if (downloadUrl == null || checksum == null)
				throw new FailedException();

			updatePath = downloadUrl;
			updateChecksum = checksum;
			Status = UpdateStatus.Available;
		}
		else {
			Status = UpdateStatus.Unavailable;
		}
	}

	public static void Update() {
		if (updatePath == null)
			return;

		PopupManager.Add(new ConfirmPopup($"Update to latest {(UpdateService.Nightly ? "nightly" : "version")}?").Okay(async () => {
			PopupManager.Add(new InfoPopup("Downloading, please wait."));
			Logger.Note($"Downloading {updatePath} {updateChecksum}");
			try {
				await Updater.Download(updatePath, updateChecksum!);
				Logger.Note($"Downloaded");
			} catch (Exception ex) {
				Logger.Error("Failed to download");
				Logger.Error(ex);
				PopupManager.Add(new InfoPopup("Failed to download update."));
			}
		}));
	}

	private static bool isChecking;

	public static async void Retry() {
		if (isChecking)
			return;

		isChecking = true;
		Status = UpdateStatus.Searching;

		try {
			await CheckForUpdates();
		}
		catch (Exception ex) {
			Logger.Warn("Failed to fetch update information");
			Logger.Info(ex);
			Status = UpdateStatus.Failed;
		}
		finally {
			isChecking = false;
		}
	}

	public static void SwitchBranch() {
		PopupManager.Add(new ConfirmPopup($"Switch to the latest {(Nightly ? "Release" : "Nightly")} build?").Okay(async () => {
			PopupManager.Add(new InfoPopup("Fetching alternate branch info..."));
			await FetchAndDownloadTrack(!Nightly);
		}));
	}

	private static async Task FetchAndDownloadTrack(bool targetIsNightly) {
		try {
			string targetUrl = targetIsNightly
				? "https://api.github.com/repos/Haizlbliek/FloodForge/releases/tags/nightly"
				: "https://api.github.com/repos/Haizlbliek/FloodForge/releases/latest";

			using Stream response = await client.GetStreamAsync(targetUrl);
			JsonNode? node = await JsonNode.ParseAsync(response) ?? throw new FailedException();

			(string? downloadUrl, string? checksum) = ParseAssetData(node);
			if (downloadUrl == null || checksum == null)
				throw new FailedException();

			PopupManager.Add(new InfoPopup($"Downloading target branch, please wait..."));
			Logger.Note($"Switching track: Downloading {downloadUrl} {checksum}");
			await Updater.Download(downloadUrl, checksum);
			Logger.Note($"Downloaded successfully");
		}
		catch (Exception ex) {
			Logger.Error("Failed to switch tracks");
			Logger.Error(ex);
			PopupManager.Add(new InfoPopup("Failed to download the alternative build."));
		}
	}

	private static (string? downloadUrl, string? checksum) ParseAssetData(JsonNode node) {
		string osPart = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "Windows" : "Linux";
		string archPart = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "-arm64" : "";
		string targetFileName = $"FloodForge-{osPart}{archPart}.zip";

		JsonArray? assets = node["assets"]?.AsArray();
		if (assets != null) {
			foreach (JsonNode? asset in assets) {
				if (asset?["name"]?.ToString().Equals(targetFileName, StringComparison.InvariantCultureIgnoreCase) ?? false) {
					string? downloadUrl = asset["browser_download_url"]?.ToString();
					string? digest = asset["digest"]?.ToString();
					string? checksum = digest?.Replace("sha256:", "");
					return (downloadUrl, checksum);
				}
			}
		}
		Logger.Warn($"Could not find a release asset for {targetFileName}");
		return (null, null);
	}
}
