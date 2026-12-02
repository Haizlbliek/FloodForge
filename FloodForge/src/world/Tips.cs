namespace FloodForge;

public static class Tips {
	private static int lastIndex = -1;

	private static readonly string[] tips = [
		"Press Alt+S to re-open the splash!",
		"Press Alt+T to view the tutorial",
		"FloodForge has exciting changes every April Fools",
		"FloodForge's birthday is November 15 2024",
		"Press Ctrl+Z to undo and Ctrl+Y or Ctrl+Shift+Z to redo changes",
		"Hold Shift while dragging to select multiple rooms at once!",
		"No slugcats were harmed in the making of this tool",
		"Join the Discord!",
		"Scroll the mouse wheel to zoom in and out",
		"Press F11 to toggle fullscreen"
	];

	public static string GetRandomTip() {
		int idx;
		do {
			idx = Random.Shared.Next(tips.Length);
		} while (idx == lastIndex);
		lastIndex = idx;
		return tips[idx];
	}
}