using System.Diagnostics;
using FloodForge.Popups;
using Stride.Core.Extensions;

namespace FloodForge.World;

public class SplashArtPopup : Popup {
	protected Texture splashArt;
	protected Texture uiIcons;
	protected readonly List<IconButton> buttons = [];
	private IconButton? updateButton = null;
	protected bool showTutorialAfterClose;
	private bool noticedUpdate = false;

	protected Rect recentWorldsBounds;
	protected float scroll;
	protected float targetScroll;

	protected string tip;

	public SplashArtPopup(bool showTutorialAfterClose) {
		this.bounds = new Rect(-1f, -1f, 1f, 1f);
		this.recentWorldsBounds = new Rect(-0.89f, -0.60f, -0.1f, -0.025f);

		this.splashArt = Texture.Load(Main.AprilFools ? "assets/splash-corrupted.png" : "assets/splash.png");
		this.uiIcons = Texture.Load("assets/uiIcons.png");

		this.buttons.Add(new IconButton("Discord Server", 0f, 0f, 0.25f, 0.25f, () => {
			Process.Start(new ProcessStartInfo() { FileName = "https://discord.gg/k5BExadp4x", UseShellExecute = true });
			return false;
		}));

		if (Main.Anniversary) {
			this.buttons.Add(new IconButton("Anniversary Event", 0.25f, 0f, 0.5f, 0.25f, () => {
				PopupManager.Add(new MarkdownPopup("docs/anniversary.md"));
				return true;
			}));
		}

		this.buttons.Add(new IconButton("Support FloodForge on Ko-Fi!", 0f, 0.25f, 0.25f, 0.5f, () => {
			Process.Start(new ProcessStartInfo() { FileName = "https://ko-fi.com/haizlbliek", UseShellExecute = true });
			return false;
		}));

		this.showTutorialAfterClose = showTutorialAfterClose;

		Main.Scroll += this.Scroll;

#if !DEBUG
		string switchText = UpdateService.Nightly ? "Switch to Nightly" : "Switch to Release";
		this.buttons.Add(new IconButton(switchText, 0.25f, 0.25f, 0.5f, 0.5f, () => {
			UpdateService.SwitchBranch();
			return true;
		}));
#endif

		this.tip = Tips.GetTip();
	}

	private void RemoveUpdateButtons() {
		if (this.updateButton == null)
			return;

		this.buttons.Remove(this.updateButton);
		this.updateButton = null;
		this.noticedUpdate = false;
	}

	private void AddUpdateButtons() {
		this.RemoveUpdateButtons();
		this.noticedUpdate = true;

		if (UpdateService.Status == UpdateService.UpdateStatus.Available) {
			IconButton b = new IconButton("Update Available!", 0.5f, 0f, 0.75f, 0.25f, () => {
				UpdateService.Update();
				return true;
			});
			this.buttons.Add(b);
			this.updateButton = b;
		}

		else if (UpdateService.Status == UpdateService.UpdateStatus.Failed) {
			IconButton b = new IconButton("Failed to fetch Update", 0.75f, 0f, 1f, 0.25f, () => {
				this.RemoveUpdateButtons();
				UpdateService.Retry();
				return false;
			});
			this.buttons.Add(b);
			this.updateButton = b;
		}
	}

	protected void ClampScroll() {
		int size = Math.Max(0, RecentFiles.paths.Count - 14);

		if (this.targetScroll < -size * 0.04f + 0.01f) {
			this.targetScroll = -size * 0.04f + 0.01f;
			if (this.scroll <= -size * 0.04f + 0.02f) {
				this.scroll = -size * 0.04f - 0.02f;
			}
		}

		if (this.targetScroll > 0f) {
			this.targetScroll = 0f;
			if (this.scroll >= -0.06f) {
				this.scroll = 0.03f;
			}
		}
	}

	protected void Scroll(float x, float y) {
		if (!this.recentWorldsBounds.Inside(Mouse.Pos))
			return;

		this.targetScroll += y * 0.06f;
		this.ClampScroll();
	}

	public override void Cleanup() {
		base.Cleanup();
		this.splashArt.Dispose();
		this.uiIcons.Dispose();
	}

	public override Rect InteractBounds() {
		return new Rect(-100f, -100f, 100f, 100f);
	}

	public override void Draw() {
		if (!this.noticedUpdate && UpdateService.Finished) {
			this.AddUpdateButtons();
		}

		this.scroll += (this.targetScroll - this.scroll) * (1f - MathF.Pow(1f - Settings.PopupScrollSpeed, Program.Delta * 60f));

		Immediate.Color(0f, 0f, 0f);
		UI.ButtonFillRect(-0.9f, -0.65f, 0.9f, 0.65f);

		Program.gl.Enable(EnableCap.Blend);
		Immediate.UseTexture(this.splashArt);
		Immediate.Color(0.75f, 0.75f, 0.75f);
		Immediate.Begin(Immediate.PrimitiveType.QUADS);
		Immediate.TexCoord(0f, 1f); Immediate.Vertex(-0.89f, 0.05f);
		Immediate.TexCoord(1f, 1f); Immediate.Vertex(0.89f, 0.05f);
		Immediate.TexCoord(1f, 0f); Immediate.Vertex(0.89f, 0.64f);
		Immediate.TexCoord(0f, 0f); Immediate.Vertex(-0.89f, 0.64f);
		Immediate.End();
		Program.gl.Disable(EnableCap.Blend);

		Immediate.Color(1f, 1f, 1f);
		UI.rodondo.Write(Main.AprilFools ? "FlodoFroge" : "FloodForge", 0f, 0.35f, 0.2f, Font.Align.MiddleCenter);
		UI.font.Write(Main.AprilFools ? "Wordle Editor" : "World Editor", 0f, 0.18f, 0.1f, Font.Align.MiddleCenter);
		UI.font.Write(UpdateService.Version.ToString(), -0.88f, 0.63f, 0.04f);

		Immediate.Color(0.8f, 0.8f, 0.8f);
		UI.font.Write("Recent worlds:", -0.88f, 0.01f, 0.03f, Font.Align.MiddleLeft);

		Program.gl.Enable(EnableCap.ScissorTest);
		UI.ScissorRect(this.recentWorldsBounds);

		for (int i = 0; i < RecentFiles.paths.Count; i++) {
			float y = this.recentWorldsBounds.y1 -0.015f - i * 0.04f - this.scroll;
			if (y + 0.015f < this.recentWorldsBounds.y0)
				break;
			if (y - 0.02f > this.recentWorldsBounds.y1)
				continue;

			Rect regionButtonRect = new Rect(this.recentWorldsBounds.x0, y - 0.02f, this.recentWorldsBounds.x1, y + 0.015f);

			if (regionButtonRect.Inside(Mouse.X, Mouse.Y) && this.recentWorldsBounds.Inside(Mouse.X, Mouse.Y)) {
				Immediate.Color(0.25f, 0.25f, 0.25f);
				UI.FillRect(regionButtonRect);

				if (Mouse.JustLeft) {
					this.Close();
					WorldParser.ImportWorld(RecentFiles.paths[i], null, !Settings.HideTutorial && !Settings.HideTutorialOnLoadWorld && this.showTutorialAfterClose);
					return;
				}
			}

			Immediate.Color(1f, 1f, 1f);
			UI.font.Write(RecentFiles.names[i], -0.88f, y, 0.03f, Font.Align.MiddleLeft);
		}
		Program.gl.Disable(EnableCap.ScissorTest);

		Immediate.Color(1f, 1f, 1f);
		UI.ButtonStrokeRect(-0.9f, -0.65f, 0.9f, 0.65f);
		UI.Line(-0.9f, 0.04f, 0.9f, 0.04f);

		const float rowHeight = 0.06f;
		const float startY = -0.02f;

		for (int i = 0; i < this.buttons.Count; i++) {
			IconButton button = this.buttons[i];
			float yOffset = i * rowHeight;

			Rect hoverRect = Rect.FromSize(0.31f, startY - yOffset, 0.59f, 0.05f);
			Rect fillRect = Rect.FromSize(0.305f, startY - 0.005f - yOffset, 0.5905f, 0.06f);

			if (hoverRect.Inside(Mouse.X, Mouse.Y)) {
				Immediate.Color(0.25f, 0.25f, 0.25f);
				UI.FillRect(fillRect);

				if (Mouse.JustLeft) {
					if (button.callback?.Invoke() ?? false) {
						this.Close();
					}
					return;
				}
			}

			Immediate.UseTexture(this.uiIcons);
			Program.gl.Enable(EnableCap.Blend);
			Immediate.Color(1f, 1f, 1f);

			UI.FillRect(UVRect.FromSize(0.31f, startY - yOffset, 0.05f, 0.05f).UV(button.UVs.u1, button.UVs.v1, button.UVs.u2, button.UVs.v2));

			Immediate.UseTexture(0);
			Program.gl.Disable(EnableCap.Blend);

			UI.font.Write(button.label, 0.37f, startY + 0.025f - yOffset, 0.03f, Font.Align.MiddleLeft);
		}

		if (Mouse.JustLeft && !new Rect(-0.9f, -0.65f, 0.9f, 0.65f).Inside(Mouse.Pos)) {
			this.Close();

			if (!Settings.HideTutorial && this.showTutorialAfterClose) {
				PopupManager.Add(new MarkdownPopup("docs/FloodForge-docs/docs/world_editor.md"));
			}
		}

		bool tipHovered = new Rect(-0.9f, -0.65f, 0.9f, -0.61f).Inside(Mouse.Pos);
		if (tipHovered && Mouse.JustLeft) {
			this.tip = Tips.GetTip(!Input.ModifiersPressed(Input.Modifier.Shift));
		}

		if (tipHovered) {
			Immediate.Color(1f, 1f, 1f);
		}
		else {
			Immediate.Color(0.7f, 0.7f, 0.7f);
		}

		UI.font.Write(this.tip, 0f, -0.64f, 0.03f, Font.Align.BottomCenter);
	}

	public override void Close() {
		Main.Scroll -= this.Scroll;
		Program.gl.Disable(EnableCap.ScissorTest);

		base.Close();
	}

	protected class IconButton {
		public string label;
		public (float u1, float v1, float u2, float v2) UVs;
		public Func<bool> callback;

		public IconButton(string label, float u1, float v1, float u2, float v2, Func<bool> callback) {
			this.label = label;
			this.UVs = (u1, v1, u2, v2);
			this.callback = callback;
		}
	}
}