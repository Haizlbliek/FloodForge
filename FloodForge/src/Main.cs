using System.Diagnostics;
using FloodForge.Droplet;
using FloodForge.Popups;
using FloodForge.World;
using Silk.NET.Input;

namespace FloodForge;

public static class Main {
	public static Random random = new Random();
	public static IInputContext input = null!;
	public static IMouse? mouse = null!;

	public static Vector2 GlobalMouse { get; private set; }
	public static bool fullscreen = false;
	public static Vector2 screenBounds;
	public const int CameraTextureWidth = 1400;
	public const int CameraTextureHeight = 800;

	public static Mode mode = Mode.World;

	public static bool Anniversary = false;
	public static bool AprilFools = false;

	public static event Action<float, float> Scroll = (x, y) => {};
	public static event Action<Key> KeyPress = (key) => {};

	private static FileStream lockFile = null!;

	public static void Initialize() {
		string sessionId = Guid.NewGuid().ToString();
		string sessionPath = $"{sessionId}.lock";
		bool crashed = false;
		foreach (string file in Directory.GetFiles(".", "*.lock")) {
			try {
				using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
					crashed = true;
				}
				File.Delete(file);
			} catch (Exception) {
			}
		}
		lockFile = new FileStream(sessionPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

		DateTime now = DateTime.Now;
		Anniversary = now.Year == 2025 && now.Month == 11 && now.Day < 22;
		AprilFools = now.Month == 4 && now.Day == 1;

		if (File.Exists("assets/version.txt")) {
			Logger.Info("FloodForge Version: " + new AppVersion(File.ReadAllText("assets/version.txt")));	
		}
		else {
			Logger.Warn("Unable to find assets/version.txt!");
		}
		Logger.Info("Initializing...");
		Preload.Initialize();
		Settings.Initialize();
		RichPresenceManager.Initialize();
		if (Settings.DisableAprilFoolsUpdates) AprilFools = false;
		Immediate.Initialize();
		UpdateService.Initialize();

		input = Program.window.CreateInput();
		for (int i = 0; i < input.Keyboards.Count; i++) {
			IKeyboard keyboard = input.Keyboards[i];
			keyboard.KeyDown += KeyDown;
			keyboard.KeyUp += KeyUp;
		}
	
		mouse = input.Mice.FirstOrDefault();
		mouse?.Scroll += OnScroll;

		UI.Initialize();

		WorldWindow.Initialize();
		DropletWindow.Initialize();
		PopupManager.Initialize();

		if (Program.patcherUpdated) {
			FloodForge.Popups.PopupManager.Add("FloodForge updated file structure\nPlease double check if mods are correct");
		}
		else if (crashed) {
			PopupManager.Add(new MarkdownPopup("docs/crash.md"));
		}
		else {
			PopupManager.Add(new SplashArtPopup(true));
		}
	}

	public static void Cleanup() {
		RichPresenceManager.Cleanup();

		lockFile.Dispose();
		File.Delete(lockFile.Name);
	}

	private static void OnScroll(IMouse mouse, ScrollWheel wheel) {
		Mouse.Scrolled(wheel);
		Scroll(wheel.X, wheel.Y);
	}

	private static void KeyDown(IKeyboard keyboard, Key key, int arg3) {
		Input.Press(key);
		KeyPress(key);
		UI.KeyPress(key);
	}

	private static void KeyUp(IKeyboard keyboard, Key key, int arg3) {
		Input.Release(key);
	}
	static Stopwatch? postRenderStopwatch = null;
	public static void Render() {
		TimeSpan postRenderSpan = TimeSpan.Zero;
		if(postRenderStopwatch != null) {
			postRenderSpan = postRenderStopwatch.Elapsed;
			postRenderStopwatch.Stop();
		}
		if (!Program.window.IsVisible) return;
		Stopwatch diagnosticsStopwatch = Stopwatch.StartNew();
		Profiler.InitProfiler();
		Profiler.Debug.AddProfilerMessage($"postRenderSpan: {Math.Floor(postRenderSpan.TotalMilliseconds * 1000) / 1000}ms;\ngcTimeSpan: {Math.Floor(GC.GetTotalPauseDuration().TotalMilliseconds * 1000) / 1000}ms");
		Profiler.MarkPoint("RENDER", 1);

		Immediate.MatrixMode(Immediate.EMatrixMode.PROJECTION);
		Immediate.LoadIdentity();
		float size = MathF.Min(Program.window.FramebufferSize.X, Program.window.FramebufferSize.Y);
		float offsetX = (Program.window.FramebufferSize.X * 0.5f) - size * 0.5f;
		float offsetY = (Program.window.FramebufferSize.Y * 0.5f) - size * 0.5f;
		screenBounds = ((Vector2) Program.window.FramebufferSize) / size;

		Program.gl.Viewport(0, 0, (uint) Program.window.FramebufferSize.X, (uint) Program.window.FramebufferSize.Y);
		Immediate.Ortho(-1f * screenBounds.x, 1f * screenBounds.x, -1f * screenBounds.y, 1f * screenBounds.y, 0f, 1f);

		Vector2D<int> logicalSize = Program.window.Size;
		Vector2D<int> framebufferSize = Program.window.FramebufferSize;
		float scaleX = (float) framebufferSize.X / logicalSize.X;
		float scaleY = (float) framebufferSize.Y / logicalSize.Y;

		IMouse? mouse = input.Mice.FirstOrDefault();
		if (mouse != null) {
			float physicalMouseX = mouse.Position.X * scaleX;
			float physicalMouseY = mouse.Position.Y * scaleY;

			GlobalMouse = new Vector2(
				(physicalMouseX - offsetX) / size * 2f - 1f,
				(physicalMouseY - offsetY) / size * -2f + 1f
			);
			Mouse.Update(mouse, GlobalMouse.x, GlobalMouse.y);
		}

		if (Mouse.JustLeft) {
			UI.Unfocus();
		}

		PopupManager.Block();

		Program.gl.StencilMask(0xFF);
		Program.gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);
		Program.gl.Disable(EnableCap.DepthTest);
		Program.gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

		Immediate.Color(Themes.Background);
		UI.FillRect(-screenBounds.x, -screenBounds.y, screenBounds.x, screenBounds.y);

		if (mode == Mode.World) {
			Profiler.MarkPoint("WorldWindow.Draw", 1);
			World.WorldWindow.Draw();
			Profiler.MarkPoint(-1);
		}
		else if (mode == Mode.Droplet) {
			Profiler.MarkPoint("DropletWindow.Draw", 1);
			Droplet.DropletWindow.Draw();
			Profiler.MarkPoint(-1);
		}

		PopupManager.Draw(); // REVIEW - find a way to draw dropdowns & the menu over the top of popups (see issues with SelectionButtonPopup)
		Immediate.Flush();

		PopupManager.Cleanup();

		if (Input.JustPressed(Keybind.ToggleFullscreen)) {
			fullscreen = !fullscreen;
			Program.window.WindowState = fullscreen ? Silk.NET.Windowing.WindowState.Fullscreen : Silk.NET.Windowing.WindowState.Normal;
		}
		
		if (Input.JustPressed(Keybind.ToggleDevTools)) {
			// TODO - split log and profiler into separate keybinds
			if (Profiler.profilerMode == Profiler.ProfilerMode.disabled) {
				if (Input.ModifiersPressed(Input.Modifier.Shift))
					Profiler.profilerMode = Profiler.ProfilerMode.fpsOnly;
				else
					Profiler.profilerMode = Profiler.ProfilerMode.full;
			}
			else
				Profiler.profilerMode = Profiler.ProfilerMode.disabled;
		}

		if (Input.JustPressed(Keybind.Cancel)) {
			if (PopupManager.Windows.Count > 0) {
				PopupManager.Windows.Last().Reject();
			}
			else {
				if (mode == Mode.Droplet) { // REVIEW - detect unsaved changes before showing popup? (same with Floodforge)
					PopupManager.Add(new ConfirmPopup("Exit Droplet?\nUnsaved changes will be lost").Okay(() => {
						mode = Mode.World;
						DropletWindow.Reset();
					}));
				}
				else { // REVIEW - add exit confirmation when clicking the window closed?
					PopupManager.Add(new ConfirmPopup("Exit FloodForge?").Okay(() => {
						Program.window.Close();
					}));
				}
			}
		}

		if (Input.JustPressed(Keybind.Accept)) {
			if (PopupManager.Windows.Count > 0) {
				PopupManager.Windows.Last().Accept();
			}
		}

		Input.End();

		Profiler.MarkPoint(-2);

		if (Profiler.profilerMode != Profiler.ProfilerMode.disabled) {
			if (Profiler.finalContext != null) {
				if (Profiler.profilerMode == Profiler.ProfilerMode.full) {
					string profilerText = Profiler.finalContext.ToString();
					profilerText += $"\nTotal DrawTime: {Math.Floor(Profiler.finalContext.sumSpan.TotalMilliseconds * 1000) / 1000}ms";
					profilerText += $"\n{Math.Floor(1 / Profiler.finalContext.sumSpan.TotalSeconds)} FPS";
					Profiler.AddFPSDataPoint((float) (1 / Profiler.finalContext.sumSpan.TotalSeconds));
					(float min, float max) = Profiler.GetMinMaxFPS();
					profilerText += $"\nRENDER FPS: AVG - {Math.Floor(Profiler.GetAVGFPS())}; MIN/MAX - {Math.Floor(min)} FPS/{Math.Floor(max)} FPS";
					Profiler.Debug.AddProfilerMessage(profilerText);
				}
				fpsHistory[fpsHistoryIndex] = 1/Program.Delta;
				fpsHistoryIndex = (fpsHistoryIndex + 1) % 500;
				if (fpsHistoryIndex == 0)
					populatedFPSHistory = true;
				float averageFPS = fpsHistory.Average();
				Profiler.Debug.AddProfilerMessage($"\nProgram.Delta: {Program.Delta*1000}ms;\nfps: {Math.Floor(1/Program.Delta)};\navgFPS: {averageFPS + (populatedFPSHistory ? "" : "*")}\nfpsIndex: {fpsHistoryIndex}");
			}
			Profiler.Debug.DrawProfilerMessages(Profiler.profilerMode == Profiler.ProfilerMode.full);
		}
		diagnosticsStopwatch.Stop();
		
		if(postRenderStopwatch == null) postRenderStopwatch = Stopwatch.StartNew();
		else postRenderStopwatch.Restart();
	}

	public static bool populatedFPSHistory = false;
	public static int fpsHistoryIndex = 0;
	public static float[] fpsHistory = new float[500];

	public enum Mode {
		World,
		Droplet,
	}
}