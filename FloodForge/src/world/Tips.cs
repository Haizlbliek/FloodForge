namespace FloodForge;

public static class Tips {
	private static int lastIndex = -1;

	public static string GetTip(bool getRandom = true) {
		int idx;
		do {
			idx = getRandom ? Random.Shared.Next(Mods.tips.Count) : ((lastIndex + 1) % Mods.tips.Count);
		} while (idx == lastIndex && Mods.tips.Count > 1);
		lastIndex = idx;
		return idx < Mods.tips.Count ? Mods.tips[idx] : "Fresh out of tips!";
	}
}