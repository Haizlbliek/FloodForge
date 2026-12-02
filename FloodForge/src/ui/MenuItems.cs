using FloodForge.Popups;

namespace FloodForge;

public abstract class MenuItems {
	protected UIItem[] items = [];
	protected Rect menuBarRect;
	public Dropdown? selectedDropdownButton;
	public Rect selectedDropdownRect;

	public bool Hovered() {
		return this.menuBarRect.Inside(Mouse.Pos) || (this.selectedDropdownButton != null && this.selectedDropdownRect.Inside(Mouse.Pos));
	}

	private bool DrawButton(Button button, float x, float y) {
		if (button.contextCheckCallback != null) {
			button.buttonEnabled = button.contextCheckCallback(button);
		}

		if (button.buttonEnabled || Settings.DisabledButtonsMode.value != Settings.STDisabledButtonsMode.Hide ) {
			bool buttonDark = button.Dark || (!button.buttonEnabled && Settings.DisabledButtonsMode.value == Settings.STDisabledButtonsMode.Grey);
			UI.ButtonResponse buttonResponse;
			if (!button.useUITexture) {
				UI.TextButtonMods mods = new UI.TextButtonMods();
				if (buttonDark)
					mods.textColor = Themes.TextDisabled;
				buttonResponse = UI.TextButton(button.Text, Rect.FromSize(x, y, button.Size.x + 0.02f, 0.04f), mods);
			}
			else {
				UI.TextureButtonMods mods = new UI.TextureButtonMods();
				if (buttonDark)
					mods.textureColor = Themes.TextDisabled;
				buttonResponse = UI.TextureButton(UVRect.FromSize(x, y, 0.04f, 0.04f).AtlasUV(button.Text), mods);
			}
			if (buttonResponse) {
				if (button.buttonEnabled) {
					button.onClick?.Invoke(button);
				}
				else if (button.disabledInteractMessage != null) {
					PopupManager.Add(new InfoPopup(button.disabledInteractMessage));
				}

				if (!button.preventClose && button.buttonEnabled) this.selectedDropdownButton = null;
			}
			return true;
		}

		return false;
	}

	public void Draw() {
		this.menuBarRect = new Rect(-Main.screenBounds.x, Main.screenBounds.y, Main.screenBounds.x, Main.screenBounds.y - 0.06f);

		Immediate.Color(Themes.Popup);
		UI.FillRect(this.menuBarRect);

		Immediate.Color(Themes.Border);
		UI.Line(this.menuBarRect.x0, this.menuBarRect.y0, this.menuBarRect.x1, this.menuBarRect.y0);

		float x = -Main.screenBounds.x + 0.01f;

		bool hoveringDropdownButton = false;

		foreach (UIItem item in this.items) {
			float width = item.Size.x + 0.02f;

			if (item is Dropdown dropdown && this.selectedDropdownButton == dropdown) {
				float y = Main.screenBounds.y - 0.1f;

				float maxWidth = width;
				int activeButtonsCount = 0;
				foreach (Button button in dropdown.buttons) {
					if (button.buttonEnabled || Settings.DisabledButtonsMode.value != Settings.STDisabledButtonsMode.Hide) {
						maxWidth = MathF.Max(maxWidth, button.Size.x + 0.02f);
						activeButtonsCount++;
					}
				}
				Rect extendedRect = Rect.FromSize(x - 0.01f, y + 0.05f, maxWidth + 0.02f, -0.05f * activeButtonsCount - 0.01f);
				this.selectedDropdownRect = extendedRect;

				Immediate.Color(Themes.Popup);
				UI.FillRect(extendedRect);

				Immediate.Color(Themes.Border);
				UI.Line(extendedRect.x0, extendedRect.y0, extendedRect.x0, extendedRect.y1);
				UI.Line(extendedRect.x0, extendedRect.y0, extendedRect.x1, extendedRect.y0);
				UI.Line(extendedRect.x1, extendedRect.y0, extendedRect.x1, extendedRect.y1);

				foreach (Button button in dropdown.buttons) {
					if (this.DrawButton(button, x, y)) {
						if (button.buttonEnabled || Settings.DisabledButtonsMode.value != Settings.STDisabledButtonsMode.Hide ) {
							y -= 0.05f;
						}
					}
				}
			}

			if (item is Button button1) {
				if (this.DrawButton(button1, x, Main.screenBounds.y - 0.05f)) {
					x += button1.useUITexture ? 0.05f : (width + 0.01f);
				}
			}
			else if (item is Dropdown dropdown1) {
				bool currentDropdownIsSelected = this.selectedDropdownButton == dropdown1;
				UI.ButtonResponse response = UI.TextButton(item.Text, Rect.FromSize(x, Main.screenBounds.y - 0.05f, width, 0.04f), new UI.TextButtonMods { selected = this.selectedDropdownButton == item });
				if (response.hovered) {
					hoveringDropdownButton = true;
					if (Settings.DropdownOnHover) {
						this.selectedDropdownButton = dropdown1;
					}
				}
				if (response.clicked) {
					this.selectedDropdownButton = currentDropdownIsSelected ? null : dropdown1;
				}

				x += width + 0.01f;
			}
			else if (item is Divider) {
				Immediate.Color(Themes.Border);
				UI.Line(new (x, this.menuBarRect.y1 - 0.01f), new (x, this.menuBarRect.y1 - 0.05f));
				x += 0.01f;
			}
		}
		if ((Settings.DropdownOnHover || Mouse.JustLeft) && this.selectedDropdownButton != null && !(hoveringDropdownButton || this.selectedDropdownRect.Inside(Mouse.Pos))) {
			this.selectedDropdownButton = null;
		}
	}

	public abstract class UIItem {
		private string text;
		public Vector2 Size { get; protected set; }

		public string Text {
			get => this.text;
			set {
				this.text = value;
				this.CalculateSize();
			}
		}

		protected virtual void CalculateSize() {
			this.Size = UI.font.Measure(this.text, 0.03f);
		}

		public UIItem(string text) {
			this.text = text;
			this.CalculateSize();
		}
	}

	public class Dropdown : UIItem {
		public readonly List<Button> buttons;

		public Dropdown(string name, List<Button> buttons) : base(name) {
			this.buttons = buttons;
		}
	}

	public class Button : UIItem {
		public bool useUITexture = false;
		public Action<Button>? onClick;
		public Func<Button, bool>? contextCheckCallback;
		public bool buttonEnabled = true;
		public string? disabledInteractMessage;
		public virtual bool Dark => false;
		public bool preventClose = false;

		public Button(string text, Action<Button>? callback, bool useUITexture = false) : base(text) {
			this.onClick = callback;
			this.contextCheckCallback = null;
			this.useUITexture = useUITexture;
		}

		public Button(string text, Action<Button>? callback, Func<Button, bool>? contextCheckCallback, string? disabledInteractMessage = null, bool useUITexture = false) : this(text, callback, useUITexture) {
			this.contextCheckCallback = contextCheckCallback;
			this.disabledInteractMessage = disabledInteractMessage;
		}
	}

	public class ToggleButton : Button {
		private readonly string format;
		private readonly Func<bool> get;
		private readonly Action<bool> set;

		public ToggleButton(string format, Func<bool> get, Action<bool> set, Func<Button, bool>? contextCheckCallback = null, string? disabledInteractMessage = null, bool useUITexture = false) : base("", null, contextCheckCallback, disabledInteractMessage, useUITexture) {
			this.format = format;
			this.get = get;
			this.set = set;
			this.preventClose = true;

			this.onClick = _ => {
				this.set(!this.get());
				this.SetText();
			};
			this.SetText();
		}

		private void SetText() {
			bool clicked = this.get();
			int start = this.format.IndexOf('<');
			int mid = this.format.IndexOf('|', start + 1);
			int end = this.format.IndexOf('>', mid + 1);

			if (start == -1 || mid == -1 || end == -1) {
				this.Text = this.format;
				return;
			}

			string trueText = this.format[(start + 1)..mid];
			string falseText = this.format[(mid + 1)..end];

			this.Text = this.format[..start] + (clicked ? trueText : falseText) + this.format[(end + 1)..];
		}
	}

	protected class Divider : UIItem {
		public Divider() : base("") {}
	}
}