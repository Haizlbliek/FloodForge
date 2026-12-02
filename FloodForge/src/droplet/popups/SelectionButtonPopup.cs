using FloodForge.Droplet;

namespace FloodForge.Popups;

public class SelectionButtonPopup : Popup {
	protected override bool Resizable => false;
	public override bool Draggable => false;
	protected UVRect clearButton;
	protected UVRect copyButton;
	protected UVRect cutButton;
	protected UVRect pasteButton;
	protected UVRect eraseButton;
	protected string hoverText = "";

	public SelectionButtonPopup() {
		this.SetSize(new (0.34f, 0.07f));
	}

	public void SetPosition(Vector2 position) {
		this.bounds = new Rect(position.x, position.y, position.x + 0.3f, position.y + 0.07f);
	}

	public override bool InsideBoundsOrIncluder(Vector2 mousePos) => this.InteractBounds().Inside(mousePos);

	public Vector2 GetBottomLeft() {
		return new Vector2(this.bounds.x0, this.bounds.y1);
	}
	
	public override void Draw() {
		if (DropletWindow.selectionState == DropletWindow.SelectionState.NotSelecting) {
			this.Close();
			return;
		}

		bool useStencil = DropletWindow.menuItems.selectedDropdownButton != null;
		if (useStencil) {
			Program.gl.Enable(EnableCap.StencilTest);
			Program.gl.Clear((uint)GLEnum.StencilBufferBit);
			Program.gl.StencilOp(GLEnum.Keep, GLEnum.Keep, GLEnum.Replace);
			Program.gl.StencilFunc(GLEnum.Always, 1, 0xFF);
			Program.gl.StencilMask(0xFF);
			Program.gl.ColorMask(false, false, false, false);
			UI.FillRect(DropletWindow.menuItems.selectedDropdownRect);
			UI.StrokeRect(DropletWindow.menuItems.selectedDropdownRect);
			Program.gl.ColorMask(true, true, true, true);
			Program.gl.StencilFunc(GLEnum.Notequal, 1, 0xFF);
			Program.gl.StencilMask(0x00);
		}
		Program.gl.Enable(EnableCap.ScissorTest);
		Rect roomViewBounds = new Rect(-Main.screenBounds.x, -Main.screenBounds.y, Main.screenBounds.x - DropletWindow.sideBarWidth, Main.screenBounds.y - DropletWindow.topBarHeight);
		UI.ScissorRect(roomViewBounds);
		bool mouseInWindow = roomViewBounds.Inside(Mouse.X, Mouse.Y);
		this.hoverText = "";

		this.clearButton = new UVRect(this.bounds.x0 + 0.01f, this.bounds.y0 + 0.01f, this.bounds.x0 + 0.06f, this.bounds.y1 - 0.01f).AtlasUV("Cross");
		UI.ButtonResponse clearResponse = UI.TextureButton(this.clearButton, new(){ disabled = !mouseInWindow });
		if (mouseInWindow) {
			if (clearResponse.clicked) {
				DropletWindow.CancelSelection();
			}
			if (clearResponse.hovered) {
				this.hoverText = "Cancel";
			}
		}
		
		if (DropletWindow.selectionState == DropletWindow.SelectionState.DoneCreatingRectangle) {
			this.copyButton = new UVRect(this.bounds.x0 + 0.07f, this.bounds.y0 + 0.01f, this.bounds.x0 + 0.12f, this.bounds.y1 - 0.01f).AtlasUV("Page");
			UI.ButtonResponse copyResponse = UI.TextureButton(this.copyButton, new(){ disabled = !mouseInWindow });
			if (mouseInWindow) {
				if (copyResponse.clicked || Input.JustPressed(Keybind.Copy)) {
					DropletWindow.selectionModificationMode = DropletWindow.SelectionModificationMode.Copy;
					DropletWindow.InitiateSelectionMove();
				}
				if (copyResponse.hovered) {
					this.hoverText = "Copy";
				}
			}

			this.cutButton = new UVRect(this.bounds.x0 + 0.13f, this.bounds.y0 + 0.01f, this.bounds.x0 + 0.18f, this.bounds.y1 - 0.01f).AtlasUV("ArrowUp");
			UI.ButtonResponse cutResponse = UI.TextureButton(this.cutButton, new(){ disabled = !mouseInWindow });
			if (mouseInWindow) {
				if (cutResponse.clicked || Input.JustPressed(Keybind.Cut)) {
					DropletWindow.selectionModificationMode = DropletWindow.SelectionModificationMode.Cut;
					DropletWindow.InitiateSelectionMove();
				}
				if (cutResponse.hovered) {
					this.hoverText = "Cut";
				}
			}

			this.eraseButton = new UVRect(this.bounds.x0 + 0.19f, this.bounds.y0 + 0.01f, this.bounds.x0 + 0.24f, this.bounds.y1 - 0.01f).AtlasUV("ExclamationMark");
			UI.ButtonResponse eraseResponse = UI.TextureButton(this.eraseButton, new(){ disabled = !mouseInWindow });
			if (mouseInWindow) {
				if (eraseResponse.clicked || Input.JustPressed(Keybind.Delete)) {
					DropletWindow.selectionModificationMode = DropletWindow.SelectionModificationMode.Cut;
					DropletWindow.InitiateSelectionMove();
					this.Close();
				}
				if (eraseResponse.hovered) {
					this.hoverText = "Erase";
				}
			}
		}
		else if (DropletWindow.selectionState == DropletWindow.SelectionState.InMoveMode) {
			this.pasteButton = new UVRect(this.bounds.x0 + 0.07f, this.bounds.y0 + 0.01f, this.bounds.x0 + 0.12f, this.bounds.y1 - 0.01f).AtlasUV("ArrowDown");
			UI.ButtonResponse pasteResponse = UI.TextureButton(this.pasteButton, new(){ disabled = !mouseInWindow });
			if (mouseInWindow) {
				if (pasteResponse.clicked || Input.JustPressed(Keybind.Paste)) {
					DropletWindow.FinaliseSelection();
					this.Close();
				}
				if (pasteResponse.hovered) {
					this.hoverText = "Paste";
				}
			}
		}
		Program.gl.Disable(EnableCap.ScissorTest);

		if (this.hoverText.Length != 0) {
			float width = UI.font.Measure(this.hoverText, 0.03f).x;
			Rect hoverRect = Rect.FromSize(Mouse.X, Mouse.Y, width + 0.02f, 0.05f);
			if (hoverRect.x1 > Main.screenBounds.x) {
				hoverRect += new Vector2(Main.screenBounds.x - hoverRect.x1, 0f);
			}
			if (hoverRect.y1 > Main.screenBounds.y) {
				hoverRect += new Vector2(0f, Main.screenBounds.y - hoverRect.y1);
			}

			Immediate.Color(Themes.Background);
			UI.FillRect(hoverRect);
			Immediate.Color(Themes.Text);
			UI.font.Write(this.hoverText, hoverRect.x0 + 0.01f, hoverRect.CenterY, 0.03f, Font.Align.MiddleLeft);
			Immediate.Color(Themes.Border);
			UI.StrokeRect(hoverRect);
		}
		if (useStencil) {
			Program.gl.StencilFunc(GLEnum.Always, 1, 0xFF);
			Program.gl.StencilMask(0xFF);
			Program.gl.Disable(EnableCap.StencilTest);
		}
	}

	public override void Close() {
		if (DropletWindow.selectionState != DropletWindow.SelectionState.CreatingRectangle) {
			DropletWindow.selectionState = DropletWindow.SelectionState.NotSelecting;
		}
		base.Close();
	}
}