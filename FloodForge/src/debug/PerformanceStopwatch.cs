using System.Diagnostics;

namespace FloodForge;

public class PerformanceStopwatch {
	private readonly Stopwatch st;

	public PerformanceStopwatch() {
		this.st = Stopwatch.StartNew();
	}

	public void Restart() {
		this.st.Restart();
	}

	public void End(string name) {
		Logger.Info($"[Perf] {name}: {this.st.ElapsedMilliseconds}ms");
		this.st.Restart();
	}
}