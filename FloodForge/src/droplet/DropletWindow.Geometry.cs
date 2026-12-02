using FloodForge.History;
using FloodForge.Popups;
using FloodForge.World;

namespace FloodForge.Droplet;

public static partial class DropletWindow {
	private static Vector2i drawStart;
	private static DrawingState drawingState = DrawingState.NoDrawing;
	private enum DrawingState {
		NoDrawing,
		CreatingRectangleMouseL,
		CreatingRectangleMouseR,
		DrawingStroke,
		DrawingLineL,
		DrawingLineR,
	}
	private static Vector2i selectionStart;
	// private static Vector2i selectionEnd;
	private static HashSet<Vector2i> selectedTiles = [];
	private static Dictionary<Vector2i, uint> selectionGeometry = [];
	private static SelectionButtonPopup? selectionButtonPopup;
	public static SelectionState selectionState = SelectionState.NotSelecting;
	public enum SelectionState {
		NotSelecting,
		CreatingRectangle,
		DoneCreatingRectangle,
		InMoveMode,
	}
	private enum SelectionOp { Replace, Add, Remove, Intersect, Xor }

	private static bool dragging = false;
	private static Vector2i totalDragged;
	private static Vector2i currentDragged;
	public static SelectionModificationMode selectionModificationMode = SelectionModificationMode.None;
	public enum SelectionModificationMode {
		None,
		Copy,
		Cut,
	}
	private static MassChange? cutChange;

	private static GeometryTool selectedTool = GeometryTool.Solid;
	private static GeometryTool previousTool = GeometryTool.Solid;

	private class GeometryTool : ExtEnum<GeometryTool> {
		public Vector2i uv;

		public static readonly GeometryTool Solid            = new("Wall",              new Vector2i(4, 0), register: true);
		public static readonly GeometryTool Slope            = new("Slope",             new Vector2i(5, 0), register: true);
		public static readonly GeometryTool Platform         = new("Platform",          new Vector2i(6, 0), register: true);
		public static readonly GeometryTool BackgroundWall   = new("Background Wall",   new Vector2i(7, 0), register: true);
		public static readonly GeometryTool HorizontalPole   = new("Horizontal Pole",   new Vector2i(4, 1), register: true);
		public static readonly GeometryTool VerticalPole     = new("Vertical Pole",     new Vector2i(5, 1), register: true);
		public static readonly GeometryTool Spear            = new("Spear",             new Vector2i(0, 2), register: true);
		public static readonly GeometryTool Rock             = new("Rock",              new Vector2i(1, 2), register: true);
		public static readonly GeometryTool ShortcutEntrance = new("Shortcut Entrance", new Vector2i(2, 0), register: true);
		public static readonly GeometryTool Shortcut         = new("Shortcut",          new Vector2i(6, 1), register: true);
		public static readonly GeometryTool RoomExit         = new("Room Exit",         new Vector2i(0, 3), register: true);
		public static readonly GeometryTool CreatureDen      = new("Creature Den",      new Vector2i(1, 3), register: true);
		public static readonly GeometryTool WackAMoleHole    = new("Wack-a-Mole Hole",  new Vector2i(3, 3), register: true);
		public static readonly GeometryTool ScavengerDen     = new("Scavenger Den",     new Vector2i(2, 3), register: true);
		public static readonly GeometryTool GarbageWorm      = new("Garbage Worm Hole", new Vector2i(2, 1), register: true);
		public static readonly GeometryTool Wormgrass        = new("Wormgrass",         new Vector2i(2, 2), register: true);
		public static readonly GeometryTool BatflyHive       = new("Batfly Hive",       new Vector2i(3, 2), register: true);
		public static readonly GeometryTool Waterfall        = new("Waterfall",         new Vector2i(3, 1), register: true);
		public static readonly GeometryTool Selection        = new("Selection",         new Vector2i(7, 1), register: true);

		public GeometryTool(string id, Vector2i uv, bool register = false) : base(id, register) {
			this.uv = uv;
		}
	}
	private static GeometryTool[] ActiveTools => Settings.DropletAutoShortcutEntrance
		? [.. GeometryTool.All.Where(t => t != GeometryTool.ShortcutEntrance)]
		: [.. GeometryTool.All];

	private static bool ShortcutAir(uint v) {
		uint w = v & 15;
		return w == Room.TILE_AIR || w == Room.TILE_SLOPE || w == Room.TILE_PLATFORM;
	}

	private static void VerifyShortcut(int x, int y) {
		if ((LoadedRoom.GetTile(x, y) & Room.FLAG_SHORTCUT) == 0) return;

		bool shortcutEntrance = false;
		if (
			(LoadedRoom.GetTile(x - 1, y - 1) & 15) == Room.TILE_SOLID && (LoadedRoom.GetTile(x + 1, y - 1) & 15) == Room.TILE_SOLID &&
			(LoadedRoom.GetTile(x - 1, y + 1) & 15) == Room.TILE_SOLID && (LoadedRoom.GetTile(x + 1, y + 1) & 15) == Room.TILE_SOLID
		) {
			int dir = 0;
			dir += ShortcutAir(LoadedRoom.GetTile(x - 1, y)) ? 1 : 0;
			dir += ShortcutAir(LoadedRoom.GetTile(x + 1, y)) ? 2 : 0;
			dir += ShortcutAir(LoadedRoom.GetTile(x, y - 1)) ? 4 : 0;
			dir += ShortcutAir(LoadedRoom.GetTile(x, y + 1)) ? 8 : 0;
			dir += ((LoadedRoom.GetTile(x - 1, y) & Room.FLAG_SHORTCUT) > 0) ? 16 : 0;
			dir += ((LoadedRoom.GetTile(x + 1, y) & Room.FLAG_SHORTCUT) > 0) ? 32 : 0;
			dir += ((LoadedRoom.GetTile(x, y - 1) & Room.FLAG_SHORTCUT) > 0) ? 64 : 0;
			dir += ((LoadedRoom.GetTile(x, y + 1) & Room.FLAG_SHORTCUT) > 0) ? 128 : 0;

			if (dir == 1 + 32 || dir == 2 + 16 || dir == 4 + 128 || dir == 8 + 64) {
				shortcutEntrance = true;
			}
		}

		if (shortcutEntrance) {
			LoadedRoom.geometry[x * LoadedRoom.height + y] = (LoadedRoom.geometry[x * LoadedRoom.height + y] & 0xFFFFFFF0) | Room.TILE_SHORTCUT_ENTRANCE;
		}
		else {
			if ((LoadedRoom.geometry[x * LoadedRoom.height + y] & 15) == Room.TILE_SHORTCUT_ENTRANCE) {
				LoadedRoom.geometry[x * LoadedRoom.height + y] = (LoadedRoom.geometry[x * LoadedRoom.height + y] & 0xFFFFFFF0) | Room.TILE_SOLID;
			}
		}
	}

	public static void SetFlag(int x, int y, uint mask, bool remove) {
		if (remove) LoadedRoom.geometry[x * LoadedRoom.height + y] &= ~mask;
		else LoadedRoom.geometry[x * LoadedRoom.height + y] |= mask;
	}

	public static void SetDenFlag(int x, int y, uint mask, bool remove) {
		int index = x * LoadedRoom.height + y;
		bool hasFlag = (LoadedRoom.geometry[index] & mask) != 0;
		LoadedRoom.geometry[index] &= ~(Room.FLAG_ROOM_EXIT | Room.FLAG_DEN | Room.FLAG_SCAVENGER_DEN | Room.FLAG_WACK_A_MOLE_HOLE | Room.FLAG_GARBAGE_WORM_HOLE);

		if (remove) {
			if (hasFlag)
				LoadedRoom.geometry[index] &= ~(mask | Room.FLAG_SHORTCUT);
		}
		else {
			LoadedRoom.geometry[index] |= mask | Room.FLAG_SHORTCUT;
		}

		if (Settings.DropletAutoShortcutEntrance) {
			VerifyShortcut(x, y);
			VerifyShortcut(x - 1, y);
			VerifyShortcut(x + 1, y);
			VerifyShortcut(x, y - 1);
			VerifyShortcut(x, y + 1);
		}
	}

	private static void ApplyTool(int x, int y, bool right) {
		if (x < 0 || y < 0 || x >= LoadedRoom.width || y >= LoadedRoom.height) return;

		int geometryIndex = x * LoadedRoom.height + y;
		uint oldValue = LoadedRoom.geometry[geometryIndex];
		bool hasBackground = (oldValue & Room.FLAG_BACKGROUND_SOLID) != 0;
		if (selectedTool == GeometryTool.Solid) {
			LoadedRoom.geometry[geometryIndex] = right ? oldValue & Room.FLAG_BACKGROUND_SOLID : oldValue | Room.TILE_SOLID;
		}
		else if (selectedTool == GeometryTool.Slope) {
			if (right) {
				LoadedRoom.geometry[geometryIndex] = Room.TILE_AIR;
			}
			else {
				int bits = 0;
				bits += ((LoadedRoom.GetTile(x - 1, y) & 15) == Room.TILE_SOLID) ? 1 : 0;
				bits += ((LoadedRoom.GetTile(x + 1, y) & 15) == Room.TILE_SOLID) ? 2 : 0;
				bits += ((LoadedRoom.GetTile(x, y - 1) & 15) == Room.TILE_SOLID) ? 4 : 0;
				bits += ((LoadedRoom.GetTile(x, y + 1) & 15) == Room.TILE_SOLID) ? 8 : 0;

				if ((LoadedRoom.GetTile(x - 1, y) & 15) == Room.TILE_SLOPE || (LoadedRoom.GetTile(x + 1, y) & 15) == Room.TILE_SLOPE ||
					(LoadedRoom.GetTile(x, y - 1) & 15) == Room.TILE_SLOPE || (LoadedRoom.GetTile(x, y + 1) & 15) == Room.TILE_SLOPE) {
					bits = -1;
				}

				uint type = 4;
				if (bits == 1 + 4) type = 0;
				else if (bits == 1 + 8) type = 1;
				else if (bits == 2 + 4) type = 2;
				else if (bits == 2 + 8) type = 3;

				if (type != 4) {
					LoadedRoom.geometry[geometryIndex] = (Room.TILE_SLOPE + Room.FLAG_SLOPE_1 * type) | (hasBackground ? Room.FLAG_BACKGROUND_SOLID : Room.FLAG_NONE);
				}
			}
		}
		else if (selectedTool == GeometryTool.Platform) LoadedRoom.geometry[geometryIndex] = (right ? Room.TILE_AIR : Room.TILE_PLATFORM) | (hasBackground ? Room.FLAG_BACKGROUND_SOLID : Room.FLAG_NONE);
		else if (selectedTool == GeometryTool.VerticalPole) SetFlag(x, y, Room.FLAG_VERTICAL_POLE, right);
		else if (selectedTool == GeometryTool.HorizontalPole) SetFlag(x, y, Room.FLAG_HORIZONTAL_POLE, right);
		else if (selectedTool == GeometryTool.BackgroundWall) SetFlag(x, y, Room.FLAG_BACKGROUND_SOLID, right);
		else if (selectedTool == GeometryTool.RoomExit) SetDenFlag(x, y, Room.FLAG_ROOM_EXIT, right);
		else if (selectedTool == GeometryTool.CreatureDen) SetDenFlag(x, y, Room.FLAG_DEN, right);
		else if (selectedTool == GeometryTool.ScavengerDen) SetDenFlag(x, y, Room.FLAG_SCAVENGER_DEN, right);
		else if (selectedTool == GeometryTool.WackAMoleHole) SetDenFlag(x, y, Room.FLAG_WACK_A_MOLE_HOLE, right);
		else if (selectedTool == GeometryTool.GarbageWorm) SetFlag(x, y, Room.FLAG_GARBAGE_WORM_HOLE, right);
		else if (selectedTool == GeometryTool.Wormgrass) SetFlag(x, y, Room.FLAG_WORMGRASS, right);
		else if (selectedTool == GeometryTool.BatflyHive) SetFlag(x, y, Room.FLAG_BATFLY_HIVE, right);
		else if (selectedTool == GeometryTool.Waterfall) SetFlag(x, y, Room.FLAG_WATERFALL, right);
		else if (selectedTool == GeometryTool.Rock) SetFlag(x, y, Room.FLAG_ROCK, right);
		else if (selectedTool == GeometryTool.Spear) SetFlag(x, y, Room.FLAG_SPEAR, right);
		else if (selectedTool == GeometryTool.Shortcut || selectedTool == GeometryTool.ShortcutEntrance) {
			if (!right) {
				LoadedRoom.geometry[geometryIndex] |= Room.FLAG_SHORTCUT;

				if (selectedTool == GeometryTool.ShortcutEntrance) {
					LoadedRoom.geometry[geometryIndex] = (LoadedRoom.geometry[geometryIndex] & ~15u) | Room.TILE_SHORTCUT_ENTRANCE;
				}
				else if (Settings.DropletAutoShortcutEntrance) {
					VerifyShortcut(x, y);
					VerifyShortcut(x - 1, y);
					VerifyShortcut(x + 1, y);
					VerifyShortcut(x, y - 1);
					VerifyShortcut(x, y + 1);
				}
			}
			else if ((LoadedRoom.geometry[geometryIndex] & Room.FLAG_SHORTCUT) > 0) {
				LoadedRoom.geometry[geometryIndex] &= ~(Room.FLAG_ROOM_EXIT | Room.FLAG_SHORTCUT | Room.FLAG_DEN | Room.FLAG_SCAVENGER_DEN | Room.FLAG_WACK_A_MOLE_HOLE);
				if ((LoadedRoom.geometry[geometryIndex] & 15) == Room.TILE_SHORTCUT_ENTRANCE) {
					LoadedRoom.geometry[geometryIndex] = (LoadedRoom.geometry[geometryIndex] & ~15u) | Room.TILE_SOLID;
				}

				if (Settings.DropletAutoShortcutEntrance) {
					VerifyShortcut(x - 1, y);
					VerifyShortcut(x + 1, y);
					VerifyShortcut(x, y - 1);
					VerifyShortcut(x, y + 1);
				}
			}
		}

		uint newValue = LoadedRoom.geometry[geometryIndex];
		if (newValue != oldValue) dropletHistory.Apply(new TileChange(new (x, y), oldValue, newValue));
	}

	private static void FloodFill(Vector2i startTile, bool place) {
		Stack<Vector2i> items = new Stack<Vector2i>();
		HashSet<Vector2i> visited = [];

		bool wall = selectedTool == GeometryTool.Solid;
		uint setTo = place ? (wall ? Room.TILE_SOLID : Room.FLAG_BACKGROUND_SOLID) : (Room.TILE_AIR | Room.FLAG_NONE);
		uint tileData = LoadedRoom.GetTile(startTile.x, startTile.y);
		uint geoType = tileData & 15;
		bool geoBackground = (tileData & Room.FLAG_BACKGROUND_SOLID) > 0;

		dropletHistory.StartCollectingChanges([typeof(TileChange)]);
		if (geoType == Room.TILE_SOLID || geoType == Room.TILE_AIR) {
			bool solid = geoType == Room.TILE_SOLID;
			items.Push(startTile);

			while (items.Count > 0) {
				Vector2i tile = items.Pop();

				if (!visited.Add(tile) || !LoadedRoom.Inside(tile)) continue;

				uint geo = LoadedRoom.GetTile(tile);
				uint currentType = geo & 15;
				bool currentBackground = (geo & Room.FLAG_BACKGROUND_SOLID) > 0;

				if (currentType != Room.TILE_SOLID && currentType != Room.TILE_AIR && (!currentBackground | wall) && (currentType != Room.TILE_PLATFORM || wall)) continue;
				if (currentType == Room.TILE_SOLID != solid || currentBackground != geoBackground) continue;

				uint oldValue = LoadedRoom.geometry[tile.x * LoadedRoom.height + tile.y];
				LoadedRoom.geometry[tile.x * LoadedRoom.height + tile.y] = (geo & ~((!wall) ? Room.FLAG_BACKGROUND_SOLID : 15u)) | setTo;
				dropletHistory.Apply(new TileChange(tile, oldValue, LoadedRoom.geometry[tile.x * LoadedRoom.height + tile.y]));

				items.Push(new Vector2i(tile.x - 1, tile.y));
				items.Push(new Vector2i(tile.x + 1, tile.y));
				items.Push(new Vector2i(tile.x, tile.y - 1));
				items.Push(new Vector2i(tile.x, tile.y + 1));
			}
		}
		dropletHistory.GetAndApplyCollectedMassChange(dropIfEmpty: true);
	}

	private static SelectionOp GetSelectionOp() {
		bool shift = Input.ModifiersPressed(Input.Modifier.Shift);
		bool ctrl = Input.ModifiersPressed(Input.Modifier.Control);
		bool alt = Input.ModifiersPressed(Input.Modifier.Alt);

		if (alt && ctrl)
			return SelectionOp.Xor;

		if (alt)
			return SelectionOp.Intersect;

		if (ctrl)
			return SelectionOp.Remove;

		if (shift)
			return SelectionOp.Add;

		return SelectionOp.Replace;
	}

	private static HashSet<Vector2i> GetRectTiles(Vector2i a, Vector2i b) {
		HashSet<Vector2i> rect = [];
		int minX = Math.Min(a.x, b.x), maxX = Math.Max(a.x, b.x);
		int minY = Math.Min(a.y, b.y), maxY = Math.Max(a.y, b.y);
		for (int x = minX; x <= maxX; x++)
			for (int y = minY; y <= maxY; y++)
				rect.Add(new Vector2i(x, y));
		return rect;
	}

	public static void InitiateSelectionMove() {
		selectionGeometry.Clear();
		List<TileChange> tileChanges = [];
		foreach (Vector2i tile in selectedTiles) {
			selectionGeometry.Add(tile, LoadedRoom.GetTile(tile));
			if (selectionModificationMode == SelectionModificationMode.Cut && LoadedRoom.Inside(tile)) {
				tileChanges.Add(new(tile, selectionGeometry[tile], 0));
				LoadedRoom.SetTile(tile, 0);
			}
		}
		if (selectionModificationMode == SelectionModificationMode.Cut) {
			cutChange = new MassChange([.. tileChanges]);
			dropletHistory.Apply(cutChange);
		}
		else
			cutChange = null;
		selectionState = SelectionState.InMoveMode;
		totalDragged = Vector2i.Zero;
		currentDragged = Vector2i.Zero;
	}

	public static void FinaliseSelection() {
		List<Change> tileChanges = [];
		foreach (Vector2i tile in selectedTiles) {
			Vector2i dest = tile + totalDragged;
			if (LoadedRoom.Inside(dest)) {
				tileChanges.Add(new TileChange(dest, LoadedRoom.GetTile(dest), selectionGeometry[tile]));
				LoadedRoom.SetTile(dest, selectionGeometry[tile]);
			}
		}
		MassChange pasteChange = new MassChange([.. tileChanges]);
		if (cutChange != null && dropletHistory.Last == cutChange)
			cutChange.Merge(pasteChange);
		else
			dropletHistory.Apply(pasteChange);
		selectionState = SelectionState.NotSelecting;
		selectionGeometry.Clear();
	}

	private static void DrawSelectionArea() {
		if (selectedTiles.Count == 0) return;

		Program.gl.Enable(EnableCap.Blend);

		Immediate.Color(new Color(0.4f, 0.4f, 1.0f, 0.25f));
		Immediate.Begin(Immediate.PrimitiveType.QUADS);
		foreach (Vector2i tile in selectedTiles) {
			Vector2i pos = tile + currentDragged;

			float x0 = roomRect.x0 + pos.x;
			float y0 = roomRect.y1 - pos.y;
			Immediate.Vertex(x0, y0);
			Immediate.Vertex(x0 + 1, y0);
			Immediate.Vertex(x0 + 1, y0 - 1);
			Immediate.Vertex(x0, y0 - 1);
		}
		Immediate.End();

		Program.gl.Disable(EnableCap.Blend);
	}

	// TODO - find a way to have the shortcut dots not draw as solid squares
	private static void DrawSelection() {
		if (selectionGeometry.Count == 0) return;

		float selectionAlpha = 0.5f;
		int minX = int.MaxValue, minY = int.MaxValue;
		int maxX = int.MinValue, maxY = int.MinValue;

		Immediate.Color(Color.Lerp(Themes.RoomAir, Themes.RoomSolid, 0.25f));
		Immediate.Begin(Immediate.PrimitiveType.QUADS);
		foreach ((Vector2i tile, uint geo) in selectionGeometry) {
			Vector2i pos = tile + currentDragged;
			if (pos.x < minX) minX = pos.x;
			if (pos.y < minY) minY = pos.y;
			if (pos.x > maxX) maxX = pos.x;
			if (pos.y > maxY) maxY = pos.y;

			if ((geo & Room.FLAG_BACKGROUND_SOLID) > 0) {
				float x0 = roomRect.x0 + pos.x;
				float y0 = roomRect.y1 - pos.y;
				Immediate.Vertex(x0, y0);
				Immediate.Vertex(x0 + 1, y0);
				Immediate.Vertex(x0 + 1, y0 - 1);
				Immediate.Vertex(x0, y0 - 1);
			}
		}
		Immediate.End();

		Program.gl.Enable(EnableCap.Blend);

		Immediate.Begin(Immediate.PrimitiveType.QUADS);
		Immediate.Color(new Color(0.4f, 0.4f, 1.0f, selectionAlpha));
		foreach (Vector2i tile in selectionGeometry.Keys) {
			Vector2i pos = tile + currentDragged;
			float x0 = roomRect.x0 + pos.x;
			float y0 = roomRect.y1 - pos.y;
			Immediate.Vertex(x0, y0);
			Immediate.Vertex(x0 + 1, y0);
			Immediate.Vertex(x0 + 1, y0 - 1);
			Immediate.Vertex(x0, y0 - 1);
		}
		Immediate.End();

		DrawTileBlock(
			minX, minY, maxX + 1, maxY + 1,
			(x, y) => selectionGeometry.TryGetValue(new Vector2i(x, y) - currentDragged, out uint geo) ? geo : 0u,
			selectionAlpha
		);

		Program.gl.Disable(EnableCap.Blend);
	}

	private static void UpdateGeometryTab() {
		if (!(Mouse.Left || Mouse.Right) && selectionState == SelectionState.NotSelecting) {
			GeometryTool[] tools = [.. ActiveTools];
			int count = tools.Length;
			int tool = tools.IndexOf(selectedTool);

			if (Input.JustPressed(Keybind.TypeLeft)) {
				int rowStart = tool & ~3;
				int rowCount = Math.Min(4, count - rowStart); 
				tool = rowStart + (tool - rowStart + rowCount - 1) % rowCount;
			}

			if (Input.JustPressed(Keybind.TypeRight)) {
				int rowStart = tool & ~3;
				int rowCount = Math.Min(4, count - rowStart);
				tool = rowStart + (tool - rowStart + 1) % rowCount;
			}

			if (Input.JustPressed(Keybind.TypeUp)) {
				int col = tool & 3;
				int maxInCol = ((count - 1 - col) & ~3) + col; 
				tool = (tool >= 4) ? tool - 4 : maxInCol;
			}

			if (Input.JustPressed(Keybind.TypeDown)) {
				int col = tool & 3;
				tool = (tool + 4 < count) ? tool + 4 : col;
			}

			selectedTool = tools[tool];

			if (Input.JustPressed(Keybind.SelectionMode) && drawingState == DrawingState.NoDrawing) {
				if (selectedTool == GeometryTool.Selection) {
					selectedTool = previousTool;
				} else {
					previousTool = selectedTool;
					selectedTool = GeometryTool.Selection;
				}
				selectionState = SelectionState.NotSelecting;
				selectionGeometry.Clear();
			}
		}

		bool preventMouseInteraction = Mouse.Disabled || PopupManager.Windows.Any(x => x.InsideBoundsOrIncluder(Mouse.Pos)) || blockMouse;

		if (showMousePosition) {
			Immediate.Color(Color.White);
			UI.font.Write($"x:{mouseTile.x} y:{mouseTile.y}", mouseTile.x, -mouseTile.y + 1, 0.6f);
		}

		if (selectedTool == GeometryTool.Selection) {
			UpdateSelectionTool(preventMouseInteraction);
		}
		else if (!preventMouseInteraction) {
			if (drawingState == DrawingState.CreatingRectangleMouseL || drawingState == DrawingState.CreatingRectangleMouseR) { // if we are making a rectangle
				if ((drawingState == DrawingState.CreatingRectangleMouseL && !Mouse.Left) || (drawingState == DrawingState.CreatingRectangleMouseR && !Mouse.Right)) { // if we are done with dragging the rectangle
					dropletHistory.StartCollectingChanges([typeof(TileChange)]);
					for (int x = Math.Min(drawStart.x, mouseTile.x); x <= Math.Max(drawStart.x, mouseTile.x); x++) {
						for (int y = Math.Min(drawStart.y, mouseTile.y); y <= Math.Max(drawStart.y, mouseTile.y); y++) {
							ApplyTool(x, y, drawingState == DrawingState.CreatingRectangleMouseR);
						}
					}
					dropletHistory.GetAndApplyCollectedMassChange(dropIfEmpty: true);
					drawingState = DrawingState.NoDrawing; // then, return to original state
				}
			}
			else if (drawingState == DrawingState.DrawingLineL || drawingState == DrawingState.DrawingLineR) {
				if ((drawingState == DrawingState.DrawingLineL && !Mouse.Left) || (drawingState == DrawingState.DrawingLineR && !Mouse.Right)) {
					dropletHistory.StartCollectingChanges([typeof(TileChange)]);
					List <Vector2i> drawLine = RoomUtils.Line(drawStart.x, drawStart.y, mouseTile.x, mouseTile.y, selectedTool == GeometryTool.Shortcut);
					foreach (Vector2i point in drawLine) {
						if (LoadedRoom.Inside(point)) {
							ApplyTool(point.x, point.y, drawingState == DrawingState.DrawingLineR);
						}
					}
					dropletHistory.GetAndApplyCollectedMassChange(dropIfEmpty: true);
					drawingState = DrawingState.NoDrawing; // then, return to original state
				}
			}
			else if (drawingState == DrawingState.DrawingStroke) { // if we are drawing a stroke
				if (!(Mouse.Left || Mouse.Right) || Input.ModifiersPressed(Input.Modifier.Shift) || Input.ModifiersPressed(Input.Modifier.Control)) { // and are ending said stroke
					dropletHistory.GetAndApplyCollectedMassChange(dropIfEmpty: true);
					drawingState = DrawingState.NoDrawing;
				}
				else if ((Mouse.Left || Mouse.Right) && (lastMouseTile != mouseTile)) {
					List<Vector2i> drawLine = RoomUtils.Line(lastMouseTile.x, lastMouseTile.y, mouseTile.x, mouseTile.y, selectedTool == GeometryTool.Shortcut);
					foreach (Vector2i point in drawLine) {
						if (LoadedRoom.Inside(point)) {
							ApplyTool(point.x, point.y, Mouse.Right);
						}
					}
				}
			}
			else if (Input.ModifiersPressed(Input.Modifier.Shift) && (Mouse.Left || Mouse.Right)) { // if we aren't already making a rectangle but are holding shift & mouse,
				drawingState = Mouse.Left ? DrawingState.CreatingRectangleMouseL : DrawingState.CreatingRectangleMouseR; // start making a rectangle
				drawStart = mouseTile;
			}
			else if (Input.ModifiersPressed(Input.Modifier.Control) && (Mouse.Left || Mouse.Right)) {
				drawingState = Mouse.Left ? DrawingState.DrawingLineL : DrawingState.DrawingLineR;
				drawStart = mouseTile;
			}
			else if ((selectedTool == GeometryTool.Solid || selectedTool == GeometryTool.BackgroundWall) && Input.Pressed(Keybind.FloodFill) && (Mouse.JustLeft || Mouse.JustRight) && LoadedRoom.Inside(mouseTile)) {
				FloodFill(mouseTile, Mouse.JustLeft);
			}
			else if (Mouse.JustLeft || Mouse.JustRight) {
				if (drawingState == DrawingState.NoDrawing) {
					dropletHistory.StartCollectingChanges([typeof(TileChange)]);
					drawingState = DrawingState.DrawingStroke;
				}
				if (LoadedRoom.Inside(mouseTile)) {
					ApplyTool(mouseTile.x, mouseTile.y, Mouse.Right);
				}
			}

			Immediate.Color(Themes.RoomBorderHighlight);
			if (drawingState == DrawingState.CreatingRectangleMouseL || drawingState == DrawingState.CreatingRectangleMouseR) {
				int sx = Math.Min(drawStart.x, mouseTile.x);
				int sy = Math.Min(drawStart.y, mouseTile.y);
				int ex = Math.Max(drawStart.x, mouseTile.x);
				int ey = Math.Max(drawStart.y, mouseTile.y);
				UI.StrokeRect(new Rect(roomRect.x0 + sx, roomRect.y1 - sy, roomRect.x0 + ex + 1, roomRect.y1 - ey - 1));
			}
			else if (drawingState == DrawingState.DrawingLineL || drawingState == DrawingState.DrawingLineR) {
				Program.gl.Enable(EnableCap.Blend);
				Immediate.Alpha(0.5f);
				List <Vector2i> drawLine = RoomUtils.Line(drawStart.x, drawStart.y, mouseTile.x, mouseTile.y, selectedTool == GeometryTool.Shortcut);
				foreach (Vector2i point in drawLine) {
					UI.FillRect(Rect.FromSize(roomRect.x0 + point.x, roomRect.y1 - point.y - 1, 1f, 1f));
				}
				Immediate.Alpha(1f);
				Program.gl.Disable(EnableCap.Blend);
			}
			else
				UI.StrokeRect(Rect.FromSize(roomRect.x0 + mouseTile.x, roomRect.y1 - mouseTile.y - 1, 1f, 1f));
		}
	}

	private static void UpdateNOTGeometryTab() {
		CancelSelection();
	}

	public static void CancelSelection() {
		selectionState = SelectionState.NotSelecting;
		selectedTiles.Clear();
		selectionGeometry.Clear();
		selectionButtonPopup?.Close();
		selectionButtonPopup = null;
	}

	private static void UpdateSelectionTool(bool preventMouseInteraction) {
		if (selectionButtonPopup != null) {
			Vector2i topLeft = GetSelectionTopLeft() + (selectionState == SelectionState.InMoveMode ? currentDragged : Vector2i.Zero);
			selectionButtonPopup.SetPosition((new Vector2(topLeft.x, -topLeft.y) - cameraOffset) / cameraScale);
		}

		if (!preventMouseInteraction) {
			if (selectionState == SelectionState.NotSelecting) {
				if (Mouse.JustLeft) {
					selectionStart = mouseTile;
					selectedTiles.Clear();
					selectionState = SelectionState.CreatingRectangle;
				}
			}
			else if (selectionState == SelectionState.CreatingRectangle) {
				if (Mouse.Right) {
					CancelSelection();
				}
				else if (!Mouse.Left) {
					HashSet<Vector2i> dragged = GetRectTiles(selectionStart, mouseTile);
					switch (GetSelectionOp()) {
						case SelectionOp.Replace:   selectedTiles = dragged; break;
						case SelectionOp.Add:       selectedTiles.UnionWith(dragged); break;
						case SelectionOp.Remove:    selectedTiles.ExceptWith(dragged); break;
						case SelectionOp.Intersect: selectedTiles.IntersectWith(dragged); break;
						case SelectionOp.Xor:       selectedTiles.SymmetricExceptWith(dragged); break;
					}

					if (selectedTiles.Count == 0) {
						CancelSelection();
					}
					else {
						selectionState = SelectionState.DoneCreatingRectangle;
						selectionButtonPopup = new SelectionButtonPopup();
						PopupManager.Add(selectionButtonPopup, addBehind: true);
					}
				}
			}
			else if (selectionState == SelectionState.DoneCreatingRectangle) {
				if (Mouse.Right) {
					CancelSelection();
				}
				else if (Mouse.JustLeft) {
					if (GetSelectionOp() == SelectionOp.Replace) {
						selectedTiles.Clear();
					}
					selectionStart = mouseTile;
					selectionButtonPopup?.Close();
					selectionButtonPopup = null;
					selectionState = SelectionState.CreatingRectangle;
				}
			}
			else if (selectionState == SelectionState.InMoveMode) {
				if (Mouse.JustLeft && selectedTiles.Contains(mouseTile - totalDragged)) {
					drawStart = mouseTile;
					dragging = true;
				}
				if (Mouse.Left && dragging) {
					currentDragged = totalDragged + mouseTile - drawStart;
				}
				if (Mouse.LastLeft && !Mouse.Left && dragging) {
					totalDragged = currentDragged;
					dragging = false;
				}
			}
		}

		if (selectionState == SelectionState.NotSelecting) {
			Immediate.Color(Color.Grey);
			UI.StrokeRect(Rect.FromSize(roomRect.x0 + mouseTile.x, roomRect.y1 - mouseTile.y - 1, 1f, 1f));
		}
		else if (selectionState == SelectionState.CreatingRectangle) {
			if (selectedTiles.Count > 0) {
				DrawTileSetOutline(selectedTiles, Vector2i.Zero, Color.Grey);
				DrawSelectionArea();
			}

			int sx = Math.Min(selectionStart.x, mouseTile.x);
			int sy = Math.Min(selectionStart.y, mouseTile.y);
			int ex = Math.Max(selectionStart.x, mouseTile.x);
			int ey = Math.Max(selectionStart.y, mouseTile.y);
			Immediate.Color(Themes.BorderHighlight);
			UI.StrokeRect(new Rect(roomRect.x0 + sx, roomRect.y1 - sy, roomRect.x0 + ex + 1, roomRect.y1 - ey - 1));
		}
		else if (selectionState == SelectionState.DoneCreatingRectangle) {
			DrawTileSetOutline(selectedTiles, Vector2i.Zero, Color.Grey);
			DrawSelectionArea();
		}
		else if (selectionState == SelectionState.InMoveMode) {
			DrawTileSetOutline(selectedTiles, Vector2i.Zero, Color.Grey);
			DrawSelection();
			DrawTileSetOutline(selectedTiles, currentDragged, Themes.BorderHighlight);
		}
	}

	private static void DrawTileSetOutline(HashSet<Vector2i> tiles, Vector2i offset, Color color) {
		Immediate.Color(color);
		Immediate.Begin(Immediate.PrimitiveType.LINES);

		foreach (Vector2i t in tiles) {
			float x0 = roomRect.x0 + t.x + offset.x;
			float y0 = roomRect.y1 - (t.y + offset.y);
			float x1 = x0 + 1f;
			float y1 = y0 - 1f;

			if (!tiles.Contains(new(t.x - 1, t.y))) {
				Immediate.Vertex(x0, y0);
				Immediate.Vertex(x0, y1);
			}

			if (!tiles.Contains(new(t.x + 1, t.y))) {
				Immediate.Vertex(x1, y0);
				Immediate.Vertex(x1, y1);
			}

			if (!tiles.Contains(new(t.x, t.y - 1))) {
				Immediate.Vertex(x0, y0);
				Immediate.Vertex(x1, y0);
			}

			if (!tiles.Contains(new(t.x, t.y + 1))) {
				Immediate.Vertex(x0, y1);
				Immediate.Vertex(x1, y1);
			}
		}

		Immediate.End();
	}

	private static Vector2i GetSelectionTopLeft() {
		int minX = int.MaxValue, minY = int.MaxValue;
		foreach (Vector2i t in selectedTiles) {
			if (t.x < minX) minX = t.x;
			if (t.y < minY) minY = t.y;
		}
		return new Vector2i(minX, minY);
	}

	private static void DrawGeometrySidebar(Rect sidebar) {
		int i = 0;
		foreach (GeometryTool tool in ActiveTools) {
			UVRect toolRect = UVRect.FromSize(sidebar.x0 + 0.01f + i % 4 * 0.1f, sidebar.y1 - ((i / 4) + 1) * 0.1f, 0.09f, 0.09f);
			toolRect.UV(tool.uv.x / 8f, (tool.uv.y + 1) / 8f, (tool.uv.x + 1) / 8f, tool.uv.y / 8f);

			bool selected = selectedTool == tool;
			UI.ButtonResponse response = UI.TextureButton(toolRect, new UI.TextureButtonMods() {
				texture = GeometryTexture,
				textureScale = new Vector2(0.75f, 0.75f),
				selected = selected,
				textureColor = selected ? Color.White : Color.Grey
			});

			if (response.clicked) {
				if (selectedTool != tool) {
					selectionState = SelectionState.NotSelecting;
					selectionGeometry.Clear();
				}

				selectedTool = tool;
			}
			if (response.hovered) {
				hoverText = tool.Id;
			}

			i++;
		}
	}
}