using FloodForge.Popups;
using FloodForge.History;
using Stride.Core.Extensions;

namespace FloodForge.World;

public class RoomAttractivenessPopup : Popup {
	protected const float buttonSize = 1f / 14f;
	protected const float buttonPadding = 0.01f;
	protected const float groupSeparatorHeight = 0.02f;
	protected const int CreatureRows = 7;

	private readonly record struct AttractivenessOption(RoomAttractiveness Id, string Name, Color Color);
	private readonly record struct RoomState(RoomAttractiveness Attr, bool Inherited);

	private static readonly Color ConflictColor = new(1f, 0f, 1f);

	private static readonly AttractivenessOption[] AttractivenessOptions = [
		new(RoomAttractiveness.Default,   "DEFAULT",   new Color(0.5f, 0.5f, 0.5f)),
		new(RoomAttractiveness.Neutral,   "NEUTRAL",   new Color(1f,   1f,   1f)),
		new(RoomAttractiveness.Forbidden, "FORBIDDEN", new Color(1f,   0f,   0f)),
		new(RoomAttractiveness.Avoid,     "AVOID",     new Color(1f,   1f,   0f)),
		new(RoomAttractiveness.Like,      "LIKE",      new Color(0f,   1f,   0f)),
		new(RoomAttractiveness.Stay,      "STAY",      new Color(0f,   1f,   1f)),
	];

	protected HashSet<Room> rooms;
	protected RoomAttractiveness selectedAttractiveness = RoomAttractiveness.Neutral;
	protected float scroll;
	protected float targetScroll;

	public RoomAttractivenessPopup(IEnumerable<Room> rooms) {
		this.rooms = [ ..rooms ];
		this.bounds = new Rect(-0.35f, -0.35f, 0.475f, 0.35f);

		Main.Scroll += this.Scroll;
	}

	public override void Close() {
		base.Close();

		Main.Scroll -= this.Scroll;
	}

	private static bool TryGetAttractiveness(Dictionary<string, RoomAttractiveness> dict, string type, out RoomAttractiveness attr) {
		if (dict.TryGetValue(type, out attr))
			return true;

		string lower = type.ToLowerInvariant();
		if (dict.TryGetValue(lower, out attr))
			return true;

		foreach (KeyValuePair<string, RoomAttractiveness> kvp in dict) {
			if (string.Equals(kvp.Key, type, StringComparison.OrdinalIgnoreCase)) {
				attr = kvp.Value;
				return true;
			}
		}

		attr = RoomAttractiveness.Default;
		return false;
	}

	private static RoomState GetRoomState(Room? room, string type) {
		if (room != null && TryGetAttractiveness(room.data.attractiveness, type, out RoomAttractiveness roomAttr)) {
			return new RoomState(roomAttr, false);
		}
		if (TryGetAttractiveness(WorldWindow.region.defaultAttractiveness, type, out RoomAttractiveness defaultAttr)) {
			return new RoomState(defaultAttr, room != null);
		}
		return new RoomState(RoomAttractiveness.Default, false);
	}

	private (RoomState state, bool hasConflict) EvaluateCreatures(IEnumerable<string> creatureTypes) {
		bool isRegionMode = this.rooms.Count == 0;
		RoomState firstState = default;
		bool first = true;

		foreach (string type in creatureTypes) {
			if (isRegionMode) {
				RoomState state = GetRoomState(null, type);
				if (first) {
					firstState = state;
					first = false;
				}
				else if (state != firstState) {
					return (firstState, true);
				}
			}
			else {
				foreach (Room r in this.rooms) {
					RoomState state = GetRoomState(r, type);
					if (first) {
						firstState = state;
						first = false;
					}
					else if (state != firstState) {
						return (firstState, true);
					}
				}
			}
		}

		return (firstState, false);
	}

	public override void Draw() {
		base.Draw();

		if (this.collapsed)
			return;

		Immediate.Color(this.isHovered ? Themes.BorderHighlight : Themes.Border);
		UI.Line(this.bounds.x0 + 0.6f, this.bounds.y0, this.bounds.x0 + 0.6f, this.bounds.y1);

		this.scroll += (this.targetScroll - this.scroll) * (1f - MathF.Pow(1f - Settings.PopupScrollSpeed, Program.Delta * 60f));

		float centerX = this.bounds.x0 + 0.305f;
		bool isRegionMode = this.rooms.Count == 0;
		string headerText = isRegionMode
			? "Region Default:"
			: this.rooms.Count == 1
				? $"Room ({this.rooms.First().name}):"
				: $"Rooms ({this.rooms.Count} selected):";

		Immediate.Color(Themes.Text);
		UI.font.Write(headerText, centerX, this.bounds.y1 - 0.07f, 0.035f, Font.Align.TopCenter);
		UI.font.Write("Attract:", this.bounds.x0 + 0.72f, this.bounds.y1 - 0.07f, 0.035f, Font.Align.TopCenter);

		string hoverLabel = "";
		List<string>? hoverCreatures = null;
		RoomState hoverState = default;
		bool hoverConflict = false;

		Program.gl.Enable(EnableCap.ScissorTest);
		UI.ScissorRect(-Main.screenBounds.x, this.bounds.y0 + 0.01f + buttonPadding, Main.screenBounds.x, this.bounds.y1 - 0.1f - buttonPadding);
		UI.Clip(new Rect(float.NegativeInfinity, this.bounds.y0 + 0.01f + buttonPadding, float.PositiveInfinity, this.bounds.y1 - 0.1f));

		float cursorY = this.bounds.y1 - 0.1f - buttonPadding * 0.5f - this.scroll;
		float step = buttonSize + buttonPadding;

		List<KeyValuePair<string, List<string>>> groups = [.. Mods.attractivenessGroups];
		if (groups.Count > 0) {
			int groupRowCount = (groups.Count + CreatureRows - 1) / CreatureRows;
			for (int gy = 0; gy < groupRowCount; gy++) {
				for (int gx = 0; gx < CreatureRows; gx++) {
					int index = gx + gy * CreatureRows;
					if (index >= groups.Count)
						break;

					(string? groupId, List<string>? members) = groups[index];
					float rectX = centerX + (gx - 0.5f * CreatureRows) * step + buttonPadding * 0.5f;
					float rectY = cursorY - (gy + 1) * step;

					UVRect rect = UVRect.FromSize(rectX, rectY, buttonSize, buttonSize);
					Texture? texture = Mods.attractivenessGroupTextures.TryGetValue(groupId, out Texture? groupTexture) ? groupTexture : Mods.Unknown;
					UI.CenteredUV(texture, ref rect);

					(RoomState state, bool hasConflict) = this.EvaluateCreatures(members);
					bool isDimmed = !hasConflict && state.Attr == RoomAttractiveness.Default;

					UI.ButtonResponse response = UI.TextureButton(rect, new UI.TextureButtonMods() {
						texture = texture,
						textureColor = isDimmed ? Color.Grey : Color.White,
					});

					if (response.hovered) {
						hoverLabel = Mods.attractivenessGroupDisplayNames[groupId];
						hoverCreatures = members;
						hoverState = state;
						hoverConflict = hasConflict;
					}
					if (response.clicked) {
						this.SetGroupTo(this.selectedAttractiveness, members);
					}

					this.DrawCornerBadge(rectX, rectY, state, hasConflict);
				}
			}

			cursorY -= groupRowCount * step;

			float lineY = cursorY - (groupSeparatorHeight + buttonPadding) * 0.5f;
			float gridHalfWidth = 0.5f * CreatureRows * step - buttonPadding * 0.5f;
			Immediate.Color(Themes.Border);
			UI.Line(centerX - gridHalfWidth, lineY, centerX + gridHalfWidth, lineY);

			cursorY -= groupSeparatorHeight;
		}

		int countA = Mods.creatures.Count - 2;

		for (int y = 0; y <= (countA / CreatureRows); y++) {
			for (int x = 0; x < CreatureRows; x++) {
				int id = x + y * CreatureRows + 1;
				if (id >= countA)
					break;

				string type = Mods.creatures[id];
				float rectX = centerX + (x - 0.5f * CreatureRows) * step + buttonPadding * 0.5f;
				float rectY = cursorY - (y + 1) * step;
				UVRect rect = UVRect.FromSize(rectX, rectY, buttonSize, buttonSize);
				Texture texture = Mods.GetCreatureTexture(type);
				UI.CenteredUV(texture, ref rect);

				(RoomState firstState, bool hasConflict) = this.EvaluateCreatures([type]);
				bool isDimmed = !hasConflict && firstState.Attr == RoomAttractiveness.Default;

				UI.ButtonResponse response = UI.TextureButton(rect, new UI.TextureButtonMods {
					texture = texture,
					textureColor = isDimmed ? Color.Grey : Color.White
				});

				if (response.hovered) {
					hoverLabel = type;
					hoverCreatures = [type];
					hoverState = firstState;
					hoverConflict = hasConflict;
				}
				if (response.clicked) {
					this.SetAllTo(this.selectedAttractiveness, type);
				}

				this.DrawCornerBadge(rectX, rectY, firstState, hasConflict);
			}
		}

		Program.gl.Disable(EnableCap.ScissorTest);
		UI.ClearClip();

		for (int i = 0; i < AttractivenessOptions.Length; i++) {
			AttractivenessOption option = AttractivenessOptions[i];
			float y = this.bounds.y1 - 0.165f - i * 0.09f;
			Rect rect = new Rect(this.bounds.x0 + 0.61f, y - 0.02f, this.bounds.x1 - 0.01f, y + 0.02f);
			if (UI.TextButton(option.Name, rect, new UI.TextButtonMods { selected = this.selectedAttractiveness == option.Id, textColor = option.Color })) {
				this.selectedAttractiveness = option.Id;
			}
		}

		if (!hoverLabel.IsNullOrEmpty() && hoverCreatures != null && this.isHovered) {
			this.DrawTooltip(hoverLabel, hoverCreatures, hoverState, hoverConflict);
		}
	}

	private void DrawCornerBadge(float rectX, float rectY, RoomState state, bool hasConflict) {
		if (!hasConflict && state.Attr == RoomAttractiveness.Default)
			return;

		float triSize = buttonSize * 0.34f;
		float right = rectX + buttonSize;
		float top = rectY + buttonSize;

		if (hasConflict) {
			Immediate.Color(ConflictColor);
			Immediate.Begin(Immediate.PrimitiveType.TRIANGLES);
			Immediate.Vertex(right, top);
			Immediate.Vertex(right - triSize, top);
			Immediate.Vertex(right, top - triSize);
			Immediate.End();
		}
		else if (state.Inherited) {
			AttractivenessOption option = AttractivenessOptions[(int) state.Attr];
			Immediate.Color(Themes.Popup);
			Immediate.Begin(Immediate.PrimitiveType.TRIANGLES);
			Immediate.Vertex(right, top);
			Immediate.Vertex(right - triSize, top);
			Immediate.Vertex(right, top - triSize);
			Immediate.End();

			Immediate.Color(option.Color);
			Immediate.Begin(Immediate.PrimitiveType.LINE_LOOP);
			Immediate.Vertex(right, top);
			Immediate.Vertex(right - triSize, top);
			Immediate.Vertex(right, top - triSize);
			Immediate.End();
		}
		else {
			AttractivenessOption option = AttractivenessOptions[(int) state.Attr];
			Immediate.Color(option.Color);
			Immediate.Begin(Immediate.PrimitiveType.TRIANGLES);
			Immediate.Vertex(right, top);
			Immediate.Vertex(right - triSize, top);
			Immediate.Vertex(right, top - triSize);
			Immediate.End();
		}
	}

	private void DrawTooltip(string label, List<string> creatureTypes, RoomState singleState, bool hasConflict) {
		List<(string text, Color color)> segments = [($"{label}: ", Themes.Text)];
		if (!hasConflict) {
			AttractivenessOption option = AttractivenessOptions[(int) singleState.Attr];
			segments.Add((option.Name, option.Color));
			if (singleState.Inherited) {
				segments.Add((" (Region)", Themes.Text));
			}
		}
		else {
			Dictionary<RoomState, int> counts = [];
			bool isRegionMode = this.rooms.Count == 0;
			foreach (string creature in creatureTypes) {
				if (isRegionMode) {
					RoomState state = GetRoomState(null, creature);
					counts[state] = counts.GetValueOrDefault(state) + 1;
				}
				else {
					foreach (Room r in this.rooms) {
						RoomState state = GetRoomState(r, creature);
						counts[state] = counts.GetValueOrDefault(state) + 1;
					}
				}
			}
			bool first = true;
			foreach ((RoomState state, int count) in counts.OrderByDescending(kvp => kvp.Value)) {
				if (!first) {
					segments.Add((", ", Themes.Text));
				}
				first = false;

				AttractivenessOption option = AttractivenessOptions[(int) state.Attr];
				segments.Add((option.Name, option.Color));
				string detail = state.Inherited ? $" (Region, {count})" : $" ({count})";
				segments.Add((detail, Themes.Text));
			}
		}

		float totalWidth = 0.02f;
		foreach ((string? text, Color _) in segments) {
			totalWidth += UI.font.Measure(text, 0.04f).x;
		}

		Rect rect = Rect.FromSize(Mouse.X, Mouse.Y, totalWidth, 0.06f);
		Immediate.Color(Themes.Popup);
		UI.FillRect(rect);
		Immediate.Color(Themes.Border);
		UI.StrokeRect(rect);

		float cursorX = Mouse.X + 0.01f;
		float textY = Mouse.Y + 0.03f;

		foreach ((string? text, Color color) in segments) {
			Immediate.Color(color);
			UI.font.Write(text, cursorX, textY, 0.04f, Font.Align.MiddleLeft);
			cursorX += UI.font.Measure(text, 0.04f).x;
		}
	}

	protected void SetAllTo(RoomAttractiveness attr, string creature) {
		AttractivenessChange change = new AttractivenessChange(attr, creature);
		this.rooms.ForEach(change.AddRoom);
		WorldWindow.worldHistory.Apply(change);
	}

	protected void SetGroupTo(RoomAttractiveness attr, List<string> members) {
		foreach (string member in members) {
			string resolved = Mods.creatures.FirstOrDefault(c => string.Equals(c, member, StringComparison.OrdinalIgnoreCase)) ?? member;
			this.SetAllTo(attr, resolved);
		}
	}

	protected void ClampScroll() {
		float step = buttonSize + buttonPadding;
		int creatureRowCount = Math.Max(0, (Mods.creatures.Count - 3) / CreatureRows + 1);
		int groupRowCount = (Mods.attractivenessGroups.Count + CreatureRows - 1) / CreatureRows;
		float totalHeight = (creatureRowCount + groupRowCount) * step;
		if (groupRowCount > 0) {
			totalHeight += groupSeparatorHeight;
		}
		float visibleHeight = this.bounds.y1 - 0.1f - (this.bounds.y0 + 0.01f + buttonPadding);
		float size = Math.Max(0f, totalHeight - visibleHeight);
		if (this.targetScroll < -size) {
			this.targetScroll = -size;
			if (this.scroll <= -size + 0.06f) {
				this.scroll = -size - 0.03f;
			}
		}

		if (this.targetScroll > 0f) {
			this.targetScroll = 0f;
			if (this.scroll >= -0.06f) {
				this.scroll = 0.03f;
			}
		}
	}

	protected void Scroll(float deltaX, float deltaY) {
		if (!this.isHovered || this.collapsed)
			return;

		this.targetScroll += deltaY * 0.06f;
		this.ClampScroll();
	}
}