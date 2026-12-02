using System.Diagnostics;
using System.Text;
using FloodForge.History;
using FloodForge.Popups;
using FloodForge.World;
using StbImageWriteSharp;
using Stride.Core.Extensions;
using static FloodForge.Main;

namespace FloodForge.Droplet;

public static class DropletWindow {
	private static bool showObjects;
	private static bool showMousePosition;

	public static readonly DropletMenuItems menuItems = new DropletMenuItems();
	// REVIEW - edit ChangeHistory so that two separate methods exist, Register & Apply, so that it's clear within code that these differ in function
	// since in droplet the change isn't actually applied, it's only registered that something has happened
	public static readonly ChangeHistory dropletHistory = new ChangeHistory(RedoChangeOnApply: false);

	private static Texture GeometryTexture = null!;
	public static bool showResize;
	public static Vector2i resizeSize;
	public static Vector2i resizeOffset;
	public static Room Room { get; private set; } = null!;

	private class EditorTab : ExtEnum<EditorTab> {
		public static readonly EditorTab Details = Register("Environment");
		public static readonly EditorTab Geometry = Register("Geometry");
		public static readonly EditorTab Camera = Register("Camera");

		public EditorTab(string id, bool register = false) : base(id, register) {
		}
	}
	public const float sideBarWidth = 0.41f;
	public const float topBarHeight = 0.12f;

	private class GeometryTool : ExtEnum<GeometryTool> {
		public Vector2i uv;

		public static readonly GeometryTool Wall           = new("Wall",              new Vector2i(4, 0), register: true);
		public static readonly GeometryTool Slope          = new("Slope",             new Vector2i(5, 0), register: true);
		public static readonly GeometryTool Platform       = new("Platform",          new Vector2i(6, 0), register: true);
		public static readonly GeometryTool BackgroundWall = new("Background Wall",   new Vector2i(7, 0), register: true);
		public static readonly GeometryTool HorizontalPole = new("Horizontal Pole",   new Vector2i(4, 1), register: true);
		public static readonly GeometryTool VerticalPole   = new("Vertical Pole",     new Vector2i(5, 1), register: true);
		public static readonly GeometryTool Spear          = new("Spear",             new Vector2i(0, 2), register: true);
		public static readonly GeometryTool Rock           = new("Rock",              new Vector2i(1, 2), register: true);
		public static readonly GeometryTool Shortcut       = new("Shortcut",          new Vector2i(6, 1), register: true);
		public static readonly GeometryTool RoomExit       = new("Room Exit",         new Vector2i(0, 3), register: true);
		public static readonly GeometryTool CreatureDen    = new("Creature Den",      new Vector2i(1, 3), register: true);
		public static readonly GeometryTool WackAMoleHole  = new("Wack-a-Mole Hole",  new Vector2i(2, 3), register: true);
		public static readonly GeometryTool ScavengerDen   = new("Scavenger Den",     new Vector2i(3, 3), register: true);
		public static readonly GeometryTool GarbageWorm    = new("Garbage Worm Hole", new Vector2i(2, 1), register: true);
		public static readonly GeometryTool Wormgrass      = new("Wormgrass",         new Vector2i(2, 2), register: true);
		public static readonly GeometryTool BatflyHive     = new("Batfly Hive",       new Vector2i(3, 2), register: true);
		public static readonly GeometryTool Waterfall      = new("Waterfall",         new Vector2i(3, 1), register: true);

		public GeometryTool(string id, Vector2i uv, bool register = false) : base(id, register) {
			this.uv = uv;
		}
	}

	private static Vector2 transformedMouse;
	private static Rect roomRect;
	private static Vector2i mouseTile;
	private static Vector2i lastMouseTile;
	private static bool blockMouse;

	private static EditorTab currentTab = EditorTab.Details;
	private static GeometryTool selectedTool = GeometryTool.Wall;

	private static RoomData.Camera? selectedCamera;

	private static uint[]? backupGeometry = null;
	private static int backupWaterHeight;
	private static bool backupWaterInFront;
	private static bool backupEnclosedRoom;
	private static int backupWidth;
	private static int backupHeight;
	private static RoomData.Camera[] backupCameras = [];
	private static List<DevObject> backupObjects = [];

	private static Vector2 cameraOffset;
	private static Vector2 lastNormalCameraOffset = Vector2.Zero;
	private static float cameraScale = 40f;
	private static float targetCameraScale = 40f;
	private static bool cameraPanning = false;
	private static bool cameraPanningBlocked = false;
	private static Vector2 cameraPanStartMouse;
	private static Vector2 cameraPanStart;
	private static Vector2 targetCameraPan;

	private static Change? lastSavedChange;

	private static string hoverText = "";

	private static int trashCanState = 0;

	private static Rect trashCanRect;

	public static void Initialize() {
		GeometryTexture = Texture.Load(Themes.GetPath("geometry.png"));
	}

	// REVIEW - add a separate class containing camera data & controls, so that camera controls are unified?
	private static void UpdateCamera() {
		bool isHoveringPopup = PopupManager.Windows.Any(x => x.InteractBounds().Inside(Mouse.Pos) && x is not SelectionButtonPopup);

		float scrollY = -Mouse.Scroll;
		if (isHoveringPopup)
			scrollY = 0f;
		float zoom = MathF.Pow(1.25f, scrollY);

		if (float.IsNaN(cameraOffset.x) || float.IsNaN(cameraOffset.y)) {
			cameraOffset = lastNormalCameraOffset;
			targetCameraPan = lastNormalCameraOffset;
			cameraPanStart = lastNormalCameraOffset;
			cameraPanStartMouse = lastNormalCameraOffset;
		}
		else {
			lastNormalCameraOffset = cameraOffset;
		}
		Vector2 previousWorldMouse = Mouse.Pos * cameraScale + cameraOffset;
		targetCameraScale *= zoom;
		if(!Input.ModifiersPressed(Input.Modifier.Alt))
			targetCameraScale = Mathf.Clamp(targetCameraScale, 2.5f, 1f * MathF.Max(Room.width, Room.height));
		cameraScale += (targetCameraScale - cameraScale) * (1f - MathF.Pow(1f - Settings.CameraZoomSpeed, Program.Delta * 60f));
		Vector2 worldMouse = Mouse.Pos * cameraScale + cameraOffset;

		cameraOffset += previousWorldMouse - worldMouse;
		targetCameraPan += previousWorldMouse - worldMouse;

		if (Mouse.Middle) {
			if (!cameraPanningBlocked && !cameraPanning) {
				if (isHoveringPopup) cameraPanningBlocked = true;
				else {
					cameraPanStart = cameraOffset;
					cameraPanStartMouse = Main.GlobalMouse;
					cameraPanning = true;
				}
			}

			if (cameraPanning && !cameraPanningBlocked) {
				targetCameraPan = cameraPanStart + cameraScale * (cameraPanStartMouse - Main.GlobalMouse);
			}
		}
		else {
			cameraPanning = false;
			cameraPanningBlocked = false;
		}

		targetCameraPan.x = Mathf.Clamp(targetCameraPan.x, -(Main.screenBounds.x - sideBarWidth) * cameraScale, Main.screenBounds.x * cameraScale + Room.width);
		targetCameraPan.y = Mathf.Clamp(targetCameraPan.y, -(Main.screenBounds.y - topBarHeight) * cameraScale - Room.height, Main.screenBounds.y * cameraScale);

		cameraOffset += (targetCameraPan - cameraOffset) * (1f - MathF.Pow(1f - Settings.CameraPanSpeed, Program.Delta * 60f));
	}

	private static Node? movingNode = null;

	private static void DrawTerrain() {
		Room.DrawTerrain(new Vector2(roomRect.x0, roomRect.y0));
	}

	private static void UpdateDetailsTab() {
		DrawTerrain();

		Node? hoveringNode = null;
		Vector2 nodeMouse = new Vector2(transformedMouse.x, transformedMouse.y + roomRect.Height) * 20f;
		float mouseDistance = 0.3f * cameraScale;
		foreach (DevObject devObject in Room.data.objects) {
			if (!devObject.ShowInDroplet) continue;

			devObject.Draw(new Vector2(roomRect.x0, roomRect.y0));

			foreach (Node node in devObject.nodes) {
				Vector2 nodePos = node.GlobalPosition;
				Color color = node.color ?? Color.Grey;

				if ((nodePos - nodeMouse).Length < mouseDistance && movingNode == null || node == movingNode) {
					Immediate.Color(color * 2f);
					hoveringNode = node;
				}
				else {
					Immediate.Color(color);
				}

				Vector2 nodeRenderPos = new Vector2(roomRect.x0 + nodePos.x / 20f, roomRect.y0 + nodePos.y / 20f);
				UI.FillCircle(nodeRenderPos.x, nodeRenderPos.y, 0.01f * cameraScale, 8);
				Immediate.Color(Color.Black);
				UI.StrokeCircle(nodeRenderPos.x, nodeRenderPos.y, 0.01f * cameraScale, 8);
			}
		}

		if (Mouse.JustLeft && hoveringNode != null) {
			movingNode = hoveringNode;
		}

		if (movingNode != null) {
			bool needsDeleted = false;

			if (movingNode.parent == null) {
				trashCanState = 1;
				movingNode.position = nodeMouse;

				if (trashCanRect.Inside(Mouse.Pos)) {
					trashCanState = 2;

					if (!Mouse.Left) {
						needsDeleted = true;
					}
				}
			}
			else {
				trashCanState = 0;
				movingNode.position = nodeMouse - movingNode.parent.GlobalPosition;
			}

			if (movingNode.devObject is TerrainHandleObject) {
				Room.visuals.terrainNeedsRefresh = true;
			}
			if (movingNode.devObject is AirPocketObject) {
				Room.visuals.waterNeedsRefresh = true;
			}

			if (!Mouse.Left) {
				if (needsDeleted) {
					Room.data.objects.Remove(movingNode.devObject);
				}

				hoveringNode = null;
				movingNode = null;
			}
		}
		else {
			trashCanState = 0;

			if (!blockMouse && Input.Pressed(Keybind.SetWaterLevel) && Room.data.waterHeight != -1) {
				int oldHeight = Room.data.waterHeight;
				Room.data.waterHeight = Room.height - mouseTile.y - 1;
				if (Room.data.waterHeight < 0) Room.data.waterHeight = 0;
				if (Room.data.waterHeight != oldHeight) {
					Room.visuals.waterNeedsRefresh = true;
					dropletHistory.Apply(new VariableChange<int>(oldHeight, Room.data.waterHeight, h => {
						Room.data.waterHeight = h;
						Room.visuals.waterNeedsRefresh = true;
						Room.visuals.Refresh();
					}));
				}
			}
		}

		Room.visuals.Refresh();
	}

	private static void UpdateNotDetailsTab() {
		if (!showObjects) return;

		DrawTerrain();

		foreach (DevObject devObject in Room.data.objects) {
			if (!devObject.ShowInDroplet) continue;

			devObject.Draw(new Vector2(roomRect.x0, roomRect.y0));
		}
	}

	private static bool ShortcutAir(uint v) {
		uint w = v % 16;
		return w == 0 || w == 2 || w == 3;
	}

	private static void VerifyShortcut(int x, int y) {
		if ((Room.GetTile(x, y) & Room.FLAG_SHORTCUT) == 0) return;

		bool shortcutEntrance = false;
		if (
			(Room.GetTile(x - 1, y - 1) % 16) == 1 && (Room.GetTile(x + 1, y - 1) % 16) == 1 &&
			(Room.GetTile(x - 1, y + 1) % 16) == 1 && (Room.GetTile(x + 1, y + 1) % 16) == 1
		) {
			int dir = 0;
			dir += ShortcutAir(Room.GetTile(x - 1, y)) ? 1 : 0;
			dir += ShortcutAir(Room.GetTile(x + 1, y)) ? 2 : 0;
			dir += ShortcutAir(Room.GetTile(x, y - 1)) ? 4 : 0;
			dir += ShortcutAir(Room.GetTile(x, y + 1)) ? 8 : 0;
			dir += ((Room.GetTile(x - 1, y) & Room.FLAG_SHORTCUT) > 0) ? 16 : 0;
			dir += ((Room.GetTile(x + 1, y) & Room.FLAG_SHORTCUT) > 0) ? 32 : 0;
			dir += ((Room.GetTile(x, y - 1) & Room.FLAG_SHORTCUT) > 0) ? 64 : 0;
			dir += ((Room.GetTile(x, y + 1) & Room.FLAG_SHORTCUT) > 0) ? 128 : 0;

			if (dir == 1 + 32 || dir == 2 + 16 || dir == 4 + 128 || dir == 8 + 64) {
				shortcutEntrance = true;
			}
		}

		if (shortcutEntrance) {
			Room.geometry[x * Room.height + y] = (Room.geometry[x * Room.height + y] & 0xFFFFFFF0) | 4;
		}
		else {
			if ((Room.geometry[x * Room.height + y] % 16) == 4) {
				Room.geometry[x * Room.height + y] = (Room.geometry[x * Room.height + y] & 0xFFFFFFF0) | 1;
			}
		}
	}

	public static void SetFlag(int x, int y, uint mask, bool remove) {
		if (remove) Room.geometry[x * Room.height + y] &= ~mask;
		else Room.geometry[x * Room.height + y] |= mask;
	}

	public static void SetDenFlag(int x, int y, uint mask, bool remove) {
		int index = x * Room.height + y;
		bool hasFlag = (Room.geometry[index] & mask) != 0;
		Room.geometry[index] &= ~(Room.FLAG_ROOM_EXIT | Room.FLAG_DEN | Room.FLAG_SCAVENGER_DEN | Room.FLAG_WACK_A_MOLE_HOLE | Room.FLAG_GARBAGE_WORM_HOLE);

		if (remove) {
			if (hasFlag)
				Room.geometry[index] &= ~(mask | Room.FLAG_SHORTCUT);
		}
		else {
			Room.geometry[index] |= mask | Room.FLAG_SHORTCUT;
			VerifyShortcut(x, y);
		}

		VerifyShortcut(x - 1, y);
		VerifyShortcut(x + 1, y);
		VerifyShortcut(x, y - 1);
		VerifyShortcut(x, y + 1);
	}

	private static void ApplyTool(int x, int y, bool right) {
		if (x < 0 || y < 0 || x >= Room.width || y >= Room.height) return;

		int geometryIndex = x * Room.height + y;
		uint oldValue = Room.geometry[geometryIndex];
		bool hasBackground = (oldValue & Room.FLAG_BACKGROUND_SOLID) != 0;
		if (selectedTool == GeometryTool.Wall) {
			Room.geometry[geometryIndex] = right ? oldValue & Room.FLAG_BACKGROUND_SOLID : oldValue | 1u;
		}
		else if (selectedTool == GeometryTool.Slope) {
			if (right) {
				Room.geometry[geometryIndex] = 0u;
			}
			else {
				int bits = 0;
				bits += ((Room.GetTile(x - 1, y) & 15) == 1) ? 1 : 0;
				bits += ((Room.GetTile(x + 1, y) & 15) == 1) ? 2 : 0;
				bits += ((Room.GetTile(x, y - 1) & 15) == 1) ? 4 : 0;
				bits += ((Room.GetTile(x, y + 1) & 15) == 1) ? 8 : 0;

				if ((Room.GetTile(x - 1, y) & 15) == 2 || (Room.GetTile(x + 1, y) & 15) == 2 ||
					(Room.GetTile(x, y - 1) & 15) == 2 || (Room.GetTile(x, y + 1) & 15) == 2) {
					bits = -1;
				}

				uint type = 4;
				if (bits == 1 + 4) type = 0;
				else if (bits == 1 + 8) type = 1;
				else if (bits == 2 + 4) type = 2;
				else if (bits == 2 + 8) type = 3;

				if (type != 4) {
					Room.geometry[geometryIndex] = (2 + Room.FLAG_SLOPE_1 * type) | (hasBackground ? Room.FLAG_BACKGROUND_SOLID : 0u);
				}
			}
		}
		else if (selectedTool == GeometryTool.Platform) Room.geometry[geometryIndex] = (right ? 0u : 3u) | (hasBackground ? Room.FLAG_BACKGROUND_SOLID : 0u);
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
		else if (selectedTool == GeometryTool.Shortcut) {
			if (!right) {
				Room.geometry[geometryIndex] |= Room.FLAG_SHORTCUT;
				VerifyShortcut(x, y);
				VerifyShortcut(x - 1, y);
				VerifyShortcut(x + 1, y);
				VerifyShortcut(x, y - 1);
				VerifyShortcut(x, y + 1);
			}
			else if ((Room.geometry[geometryIndex] & Room.FLAG_SHORTCUT) > 0) {
				Room.geometry[geometryIndex] &= ~(Room.FLAG_ROOM_EXIT | Room.FLAG_SHORTCUT | Room.FLAG_DEN | Room.FLAG_SCAVENGER_DEN | Room.FLAG_WACK_A_MOLE_HOLE);
				if ((Room.geometry[geometryIndex] % 16) == 4) {
					Room.geometry[geometryIndex] = (Room.geometry[geometryIndex] & ~15u) | 1;
				}

				VerifyShortcut(x - 1, y);
				VerifyShortcut(x + 1, y);
				VerifyShortcut(x, y - 1);
				VerifyShortcut(x, y + 1);
			}
		}
		uint newValue = Room.geometry[geometryIndex];
		if (newValue != oldValue) dropletHistory.Apply(new TileChange(new (x, y), oldValue, newValue));
	}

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
	private static Vector2i selectionEnd;
	private static uint[] selectionGeometry = [];
	private static SelectionButtonPopup? selectionButtonPopup;
	public static SelectionState selectionState = SelectionState.NotSelecting;
	public enum SelectionState {
		NotSelecting,
		PressedCtrlE,
		CreatingRectangle,
		DoneCreatingRectangle,
		InMoveMode,
	}
	private static bool dragging = false;
	private static Vector2i totalDragged;
	private static Vector2i currentDragged;
	public static SelectionModificationMode selectionModificationMode = SelectionModificationMode.None;
	public enum SelectionModificationMode {
		None,
		Copy,
		Cut
	}
	private static MassChange? cutChange;

	private static void UpdateGeometryTab() {
		if (!(Mouse.Left || Mouse.Right)) {
			GeometryTool[] tools = [.. GeometryTool.All];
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

			if (Input.JustPressed(Keybind.SelectionMode)) {
				if (drawingState == DrawingState.NoDrawing && selectionState == SelectionState.NotSelecting) {
					selectionState = SelectionState.PressedCtrlE;
				}
			}
		}

		bool preventMouseInteraction = Mouse.Disabled || PopupManager.Windows.Any(x => x.InsideBoundsOrIncluder(Mouse.Pos)) || blockMouse;

		if (showMousePosition) {
			Immediate.Color(Color.White);
			UI.font.Write($"x:{mouseTile.x} y:{mouseTile.y}", mouseTile.x, -mouseTile.y + 1, 0.6f);
		}

		if (selectionState == SelectionState.NotSelecting && !preventMouseInteraction) {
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
					List <Vector2i> drawLine = LevelUtils.Line(drawStart.x, drawStart.y, mouseTile.x, mouseTile.y, selectedTool == GeometryTool.Shortcut);
					foreach (Vector2i point in drawLine) {
						if (Room.Inside(point)) {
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
					List<Vector2i> drawLine = LevelUtils.Line(lastMouseTile.x, lastMouseTile.y, mouseTile.x, mouseTile.y, selectedTool == GeometryTool.Shortcut);
					foreach (Vector2i point in drawLine) {
						if (Room.Inside(point)) {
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
			else if ((selectedTool == GeometryTool.Wall || selectedTool == GeometryTool.BackgroundWall) && Input.Pressed(Keybind.FloodFill) && (Mouse.JustLeft || Mouse.JustRight) && Room.Inside(mouseTile)) {
				Stack<Vector2i> items = new Stack<Vector2i>();
				HashSet<Vector2i> visited = [];

				bool wall = selectedTool == GeometryTool.Wall;
				uint setTo = Mouse.JustLeft ? (wall ? 1u : Room.FLAG_BACKGROUND_SOLID) : 0u;
				uint tileData = Room.GetTile(mouseTile.x, mouseTile.y);
				uint geoType = tileData % 16;
				bool geoBackground = (tileData & Room.FLAG_BACKGROUND_SOLID) > 0;

				dropletHistory.StartCollectingChanges([typeof(TileChange)]);
				if (geoType == 1 || geoType == 0) {
					bool solid = geoType == 1;
					items.Push(mouseTile);

					while (items.Count > 0) {
						Vector2i tile = items.Pop();

						if (!visited.Add(tile)) continue;
						if (!Room.Inside(tile)) continue;

						uint geo = Room.GetTile(tile);
						uint currentType = geo % 16;
						bool currentBackground = (geo & Room.FLAG_BACKGROUND_SOLID) > 0;

						if (currentType != 1 && currentType != 0 && (!currentBackground | wall) && (currentType != 3 || wall)) continue;
						if (currentType == 1 != solid || currentBackground != geoBackground) continue;

						uint oldValue = Room.geometry[tile.x * Room.height + tile.y];
						Room.geometry[tile.x * Room.height + tile.y] = (geo & ~((!wall) ? Room.FLAG_BACKGROUND_SOLID : 15u)) | setTo;
						dropletHistory.Apply(new TileChange(tile, oldValue, Room.geometry[tile.x * Room.height + tile.y]));

						items.Push(new Vector2i(tile.x - 1, tile.y));
						items.Push(new Vector2i(tile.x + 1, tile.y));
						items.Push(new Vector2i(tile.x, tile.y - 1));
						items.Push(new Vector2i(tile.x, tile.y + 1));
					}
				}
				dropletHistory.GetAndApplyCollectedMassChange(dropIfEmpty: true);
			}
			else if (Mouse.JustLeft || Mouse.JustRight) {
				if (drawingState == DrawingState.NoDrawing) {
					dropletHistory.StartCollectingChanges([typeof(TileChange)]);
					drawingState = DrawingState.DrawingStroke;
				}
				if (Room.Inside(mouseTile)) {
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
				List <Vector2i> drawLine = LevelUtils.Line(drawStart.x, drawStart.y, mouseTile.x, mouseTile.y, selectedTool == GeometryTool.Shortcut);
				foreach (Vector2i point in drawLine) {
					UI.FillRect(Rect.FromSize(roomRect.x0 + point.x, roomRect.y1 - point.y - 1, 1f, 1f));
				}
				Immediate.Alpha(1f);
				Program.gl.Disable(EnableCap.Blend);
			}
			else
				UI.StrokeRect(Rect.FromSize(roomRect.x0 + mouseTile.x, roomRect.y1 - mouseTile.y - 1, 1f, 1f));
		}
		else if (selectionState != SelectionState.NotSelecting) {
			if (selectionButtonPopup != null) {
				float TLX = Math.Min(selectionStart.x, selectionEnd.x);
				float TLY = -Math.Min(selectionStart.y, selectionEnd.y);
				selectionButtonPopup.SetPosition((new Vector2 (TLX, TLY) - cameraOffset) / cameraScale);
			}
			if (selectionState == SelectionState.PressedCtrlE && !preventMouseInteraction) { // 0 == pressed ctrl+E
				if (Mouse.Right)
					selectionState = SelectionState.NotSelecting;
				if (Mouse.JustLeft) {
					selectionStart = mouseTile;
					selectionEnd = mouseTile;
					selectionState = SelectionState.CreatingRectangle;
				}
			}
			if (selectionState == SelectionState.CreatingRectangle) { // 1 == creating rectangle
				if (Mouse.Right && !preventMouseInteraction)
					selectionState = SelectionState.NotSelecting;
				else if (!Mouse.Left) {
					selectionEnd = mouseTile;
					// make selectionStart smallest & selectionEnd the largest
					(selectionStart, selectionEnd) = (new(Math.Min(selectionStart.x, selectionEnd.x), Math.Min(selectionStart.y, selectionEnd.y)), new(Math.Max(selectionStart.x, selectionEnd.x), Math.Max(selectionStart.y, selectionEnd.y)));
					selectionState = SelectionState.DoneCreatingRectangle;
					selectionButtonPopup = new SelectionButtonPopup();
					PopupManager.Add(selectionButtonPopup, addBehind: true);
				}
			}
			if (selectionState == SelectionState.DoneCreatingRectangle && !preventMouseInteraction) { // 2 == done creating rectangle
				if (Mouse.Right)
					selectionState = SelectionState.NotSelecting;
				// waiting for SelectionButtonPopup
			}
			if (selectionState == SelectionState.InMoveMode) {
				Rect selectionRect = new Rect(selectionStart + totalDragged, selectionEnd + totalDragged + Vector2.One);
				if (!preventMouseInteraction) {
					if (Mouse.JustLeft && selectionRect.Inside(mouseTile)) {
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
				selectionButtonPopup?.SetPosition(((selectionStart + currentDragged) * Vector2.NegY - cameraOffset) / cameraScale);
			}
			
			Immediate.Color(Color.Grey);
			if (selectionState == SelectionState.PressedCtrlE) {
				UI.StrokeRect(Rect.FromSize(roomRect.x0 + mouseTile.x, roomRect.y1 - mouseTile.y - 1, 1f, 1f));
			}
			if (selectionState == SelectionState.CreatingRectangle || selectionState == SelectionState.DoneCreatingRectangle) {
				Vector2i endPos = selectionState == SelectionState.DoneCreatingRectangle ? selectionEnd : mouseTile;
				int sx = Math.Min(selectionStart.x, endPos.x);
				int sy = Math.Min(selectionStart.y, endPos.y);
				int ex = Math.Max(selectionStart.x, endPos.x);
				int ey = Math.Max(selectionStart.y, endPos.y);
				UI.StrokeRect(new Rect(roomRect.x0 + sx, roomRect.y1 - sy, roomRect.x0 + ex + 1, roomRect.y1 - ey - 1));
			}
			if (selectionState == SelectionState.InMoveMode) {
				Rect rect = new Rect(selectionStart * Vector2.NegY, (selectionEnd + Vector2.One) * Vector2.NegY);
				Immediate.Color(Color.Grey);
				UI.StrokeRect(rect);

				DrawSelection();

				Immediate.Color(Themes.BorderHighlight);
				UI.StrokeRect(rect.x0 + currentDragged.x, rect.y0 - currentDragged.y, rect.x1 + currentDragged.x, rect.y1 - currentDragged.y);
			}
		}
	}

	public static void InitiateSelectionMove() {
		int arraySize = (selectionEnd.x + 1 - selectionStart.x) * (selectionEnd.y + 1 - selectionStart.y);
		selectionGeometry = new uint[arraySize];
		List<TileChange> tileChanges = [];
		int i = 0;
		for (int x = selectionStart.x; x <= selectionEnd.x; x++) {
			for (int y = selectionStart.y; y <= selectionEnd.y; y++) {
				selectionGeometry[i] = Room.GetTile(x, y);
				if (selectionModificationMode == SelectionModificationMode.Cut) {	
					if (x >= 0 && y >= 0 && x < Room.width & y < Room.height) {
						int index = x * Room.height + y;
						tileChanges.Add(new(new (x, y), Room.geometry[index], 0));
						Room.geometry[index] = 0;
					}
				}
				i++;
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
		Vector2i pasteStart = selectionStart + totalDragged;
		Vector2i pasteEnd = selectionEnd + totalDragged + Vector2i.One;
		List<Change> tileChanges = [];
		int i = 0;
		for (int x = pasteStart.x; x < pasteEnd.x; x++) {
			for (int y = pasteStart.y; y < pasteEnd.y; y++) {
				if (i >= selectionGeometry.Length)
					break;
				if (x >= 0 && y >= 0 && x < Room.width & y < Room.height) {
					int index = x * Room.height + y;
					tileChanges.Add(new TileChange(new (x, y), Room.geometry[index], selectionGeometry[i]));
					Room.geometry[index] = selectionGeometry[i];
				}
				i++;
			}
		}
		MassChange pasteChange = new MassChange([.. tileChanges]);
		if (cutChange != null && dropletHistory.Last == cutChange)
			cutChange.Merge(pasteChange);
		else
			dropletHistory.Apply(pasteChange);
		selectionState = SelectionState.NotSelecting;
	}

	// REVIEW - create a more streamlined version of this?
	// TODO - find a way to have the shortcut dots not draw as solid squares
	private static void DrawSelection() {
		Vector2i pasteStart = selectionStart + currentDragged;
		Vector2i pasteEnd = selectionEnd + currentDragged + Vector2i.One;
		int pasteHeight = pasteEnd.y - pasteStart.y;
		Program.gl.Enable(EnableCap.Blend);
		Immediate.Begin(Immediate.PrimitiveType.QUADS);
		float selectionAlpha = 0.5f;
		Immediate.Color(new Color(0.4f, 0.4f, 1.0f, selectionAlpha));
		Immediate.Vertex(pasteStart.x, -pasteStart.y);
		Immediate.Vertex(pasteEnd.x, -pasteStart.y);
		Immediate.Vertex(pasteEnd.x, -pasteEnd.y);
		Immediate.Vertex(pasteStart.x, -pasteEnd.y);

		int index = 0;
		for (int x = pasteStart.x; x < pasteEnd.x; x++) {
			for (int y = pasteStart.y; y < pasteEnd.y; y++) {
				float x0 = roomRect.x0 + x;
				float y0 = roomRect.y1 - y;
				float x1 = x0 + 1;
				float y1 = y0 - 1;
				uint geo = selectionGeometry[index];

				// Solid Blocks
				if ((geo % 16) == 1) {
					Immediate.Color(Themes.RoomSolid);
					Immediate.Alpha(selectionAlpha);
					Immediate.Vertex(x0, y0);
					Immediate.Vertex(x1, y0);
					Immediate.Vertex(x1, y1);
					Immediate.Vertex(x0, y1);
				}
				// Platforms
				else if ((geo % 16) == 3) {
					Immediate.Color(Themes.RoomPlatform);
					Immediate.Alpha(selectionAlpha);
					Immediate.Vertex(x0, y0);
					Immediate.Vertex(x1, y0);
					Immediate.Vertex(x1, y0 - 0.5f);
					Immediate.Vertex(x0, y0 - 0.5f);
				}
				// Slopes
				else if ((geo % 16) == 2) {
					uint type = (Room.GetTile(x, y) & (Room.FLAG_SLOPE_1 | Room.FLAG_SLOPE_2)) / Room.FLAG_SLOPE_1;
					Immediate.Color(Themes.RoomSolid);
					Immediate.Alpha(selectionAlpha);

					if (type == 0) {
						Immediate.Vertex(x0, y1);
						Immediate.Vertex(x1, y0);
						Immediate.Vertex(x0, y0);
						Immediate.Vertex(x0, y1);
					}
					else if (type == 1) {
						Immediate.Vertex(x0, y0);
						Immediate.Vertex(x1, y1);
						Immediate.Vertex(x0, y1);
						Immediate.Vertex(x0, y0);
					}
					else if (type == 2) {
						Immediate.Vertex(x0, y0);
						Immediate.Vertex(x1, y0);
						Immediate.Vertex(x1, y1);
						Immediate.Vertex(x0, y0);
					}
					else if (type == 3) {
						Immediate.Vertex(x0, y1);
						Immediate.Vertex(x1, y0);
						Immediate.Vertex(x1, y1);
						Immediate.Vertex(x0, y1);
					}
				}
				// Shortcut Entrances
				else if ((geo % 16) == 4) {
					Immediate.Color(Themes.RoomShortcutEntrance);
					Immediate.Alpha(selectionAlpha);
					Immediate.Vertex(x0, y0);
					Immediate.Vertex(x1, y0);
					Immediate.Vertex(x1, y1);
					Immediate.Vertex(x0, y1);
				}

				// Vertical Poles
				if ((geo & 16) > 0) {
					Immediate.Color(Themes.RoomPole);
					Immediate.Alpha(selectionAlpha);
					Immediate.Vertex(x0 + 0.4f, y0);
					Immediate.Vertex(x1 - 0.4f, y0);
					Immediate.Vertex(x1 - 0.4f, y1);
					Immediate.Vertex(x0 + 0.4f, y1);
				}
				// Horizontal Poles
				if ((geo & Room.FLAG_HORIZONTAL_POLE) > 0) {
					Immediate.Color(Themes.RoomPole);
					Immediate.Alpha(selectionAlpha);
					Immediate.Vertex(x0, y0 - 0.4f);
					Immediate.Vertex(x1, y0 - 0.4f);
					Immediate.Vertex(x1, y1 + 0.4f);
					Immediate.Vertex(x0, y1 + 0.4f);
				}
				index++;
			}
		}
		Immediate.End();

		Immediate.UseTexture(GeometryTexture);
		Immediate.Begin(Immediate.PrimitiveType.QUADS);

		index = 0;
		for (int x = pasteStart.x; x < pasteEnd.x; x++) {
			for (int y = pasteStart.y; y < pasteEnd.y; y++) {
				float x0 = roomRect.x0 + x;
				float y0 = roomRect.y1 - y - 1;
				float x1 = x0 + 1;
				float y1 = y0 + 1;
				uint geo = selectionGeometry[index];

				if ((geo & 15) == 4) {
					Immediate.Color(Themes.RoomShortcutRoom);
					Immediate.Alpha(selectionAlpha);
					if (((y < pasteEnd.y - 1 ? selectionGeometry[index + 1] : Room.GetTile(x, y + 1)) & Room.FLAG_SHORTCUT) > 0)
						UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0f, 0.125f, 0.125f));
					else if (((x > pasteStart.x ? selectionGeometry[index - pasteHeight] : Room.GetTile(x - 1, y)) & Room.FLAG_SHORTCUT) > 0)
						UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0f, 0.25f, 0.125f));
					else if (((x < pasteEnd.x - 1 ? selectionGeometry[index + pasteHeight] : Room.GetTile(x + 1, y)) & Room.FLAG_SHORTCUT) > 0)
						UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0f, 0.375f, 0.125f));
					else if (((y > pasteStart.y ? selectionGeometry[index - 1] : Room.GetTile(x, y - 1)) & Room.FLAG_SHORTCUT) > 0)
						UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0f, 0.5f, 0.125f));
					else
						UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0.125f, 0.25f, 0.25f));
				}
				else if ((geo & Room.FLAG_ROOM_EXIT) > 0) {
					Immediate.Color(Themes.RoomShortcutRoom);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0.375f, 0.125f, 0.5f));
				}
				else if ((geo & Room.FLAG_SHORTCUT) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0.125f, 0.125f, 0.25f));
				}

				if ((geo & Room.FLAG_DEN) > 0) {
					Immediate.Color(Themes.RoomShortcutDen);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0.375f, 0.25f, 0.5f));
				}
				if ((geo & Room.FLAG_SCAVENGER_DEN) > 0) {
					Immediate.Color(Themes.RoomShortcutDen);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0.375f, 0.375f, 0.5f));
				}
				if ((geo & Room.FLAG_WACK_A_MOLE_HOLE) > 0) {
					Immediate.Color(Themes.RoomShortcutDen);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0.375f, 0.5f, 0.5f));
				}
				if ((geo & Room.FLAG_GARBAGE_WORM_HOLE) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0.125f, 0.375f, 0.25f));
				}
				if ((geo & Room.FLAG_WORMGRASS) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0.25f, 0.375f, 0.375f));
				}
				if ((geo & Room.FLAG_BATFLY_HIVE) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0.25f, 0.5f, 0.375f));
				}
				if ((geo & Room.FLAG_WATERFALL) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0.125f, 0.5f, 0.25f));
				}
				if ((geo & Room.FLAG_ROCK) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0.25f, 0.25f, 0.375f));
				}
				if ((geo & Room.FLAG_SPEAR) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					Immediate.Alpha(selectionAlpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0.25f, 0.125f, 0.375f));
				}
				index++;
			}
		}
		Immediate.End();
		Immediate.UseTexture(null);
		Immediate.Alpha(1f);
		Program.gl.Disable(EnableCap.Blend);
	}

	private static bool DrawCameraAngle(Vector2 pos, ref Vector2 angle, bool dragging) {
		bool hovered = !blockMouse && ((transformedMouse - pos).SqrLength < 16f || (transformedMouse - (pos + angle * 4f)).Length < 0.05f * cameraScale);
		Immediate.Color(0f, 1f, 0f, hovered ? 1f : 0.5f);
		UI.StrokeCircle(pos, 4f, 20);
		UI.Line(pos, pos + angle * 4f);
		UI.StrokeCircle(pos, angle.Length * 4f, 20);
		UI.FillCircle(pos + angle * 4f, 0.01f * cameraScale, 8);

		if (dragging) {
			angle = (transformedMouse - pos) / 4f;
			if (!Input.Pressed(Keybind.UnlockCameraAngles)) {
				float len = angle.Length;
				if (len > 1f) angle /= len;
			}
			return true;
		}

		if (hovered && Mouse.JustLeft) {
			angle = (transformedMouse - pos) / 4f;
			return true;
		}

		if (hovered && Mouse.JustRight) {
			angle = Vector2.Zero;
		}

		return false;
	}

	private static readonly Vector2 cameraSizeTiles = new Vector2(70, 40);
	private static readonly Vector2 cameraSizeLarge = new Vector2(68.3f, 38.4f);
	private static readonly Vector2 cameraSizeSmall = new Vector2(51.2f, 38.4f);
	private static RoomData.Camera? draggingCamera = null;
	private static int draggingCameraAngle = -1;
	private static Vector2 dragStart;
	private static void UpdateCameraTab() {
		if (!Mouse.Left) {
			draggingCamera = null;
			draggingCameraAngle = -1;
		}

		Program.gl.Enable(EnableCap.Blend);
		int i = 1;
		bool newSelectedCamera = false;
		foreach (RoomData.Camera camera in Room.data.cameras) {
			bool selected = selectedCamera == camera;
			Vector2 center = camera.position / 20f + cameraSizeTiles * 0.5f;
			Immediate.Color(0f, 1f, 0f, selected ? 0.25f : 0.15f);
			Immediate.Begin(Immediate.PrimitiveType.QUADS);
			Immediate.Vertex(camera.position.x / 20f + camera.angles[0].x * 4f, -camera.position.y / 20f + camera.angles[0].y * 4f);
			Immediate.Vertex(camera.position.x / 20f + camera.angles[1].x * 4f + cameraSizeTiles.x, -camera.position.y / 20f + camera.angles[1].y * 4f);
			Immediate.Vertex(camera.position.x / 20f + camera.angles[2].x * 4f + cameraSizeTiles.x, -camera.position.y / 20f + camera.angles[2].y * 4f - cameraSizeTiles.y);
			Immediate.Vertex(camera.position.x / 20f + camera.angles[3].x * 4f, -camera.position.y / 20f + camera.angles[3].y * 4f - cameraSizeTiles.y);
			Immediate.End();

			Immediate.Color(0f, 0f, 0f);
			UI.StrokeRect(Rect.FromSize(center.x - cameraSizeLarge.x * 0.5f, -center.y - cameraSizeLarge.y * 0.5f, cameraSizeLarge.x, cameraSizeLarge.y));
			UI.Line(camera.position.x / 20f, -center.y, camera.position.x / 20f + cameraSizeTiles.x, -center.y);
			UI.Line(center.x, -camera.position.y / 20f, center.x, -camera.position.y / 20f - cameraSizeTiles.y);
			Immediate.Color(0.0f, 1.0f, 0.0f);
			UI.StrokeRect(Rect.FromSize(center.x - cameraSizeSmall.x * 0.5f, -center.y - cameraSizeSmall.y * 0.5f, cameraSizeSmall.x, cameraSizeSmall.y));
			Immediate.Color(1f, 1f, 1f);
			UI.font.Write(i.ToString(), center.x, -center.y, 0.0625f * cameraScale, Font.Align.MiddleCenter);
			i++;

			if (selected) {
				if (DrawCameraAngle(camera.position / 20f * Vector2.NegY, ref camera.angles[0], draggingCamera == camera && draggingCameraAngle == 0)) {
					newSelectedCamera = true; draggingCamera = camera; draggingCameraAngle = 0;
				}
				if (DrawCameraAngle(camera.position / 20f * Vector2.NegY + new Vector2(cameraSizeTiles.x, 0f), ref camera.angles[1], draggingCamera == camera && draggingCameraAngle == 1)) {
					newSelectedCamera = true; draggingCamera = camera; draggingCameraAngle = 1;
				}
				if (DrawCameraAngle(camera.position / 20f * Vector2.NegY + new Vector2(cameraSizeTiles.x, -cameraSizeTiles.y), ref camera.angles[2], draggingCamera == camera && draggingCameraAngle == 2)) {
					newSelectedCamera = true; draggingCamera = camera; draggingCameraAngle = 2;
				}
				if (DrawCameraAngle(camera.position / 20f * Vector2.NegY + new Vector2(0f, -cameraSizeTiles.y), ref camera.angles[3], draggingCamera == camera && draggingCameraAngle == 3)) {
					newSelectedCamera = true; draggingCamera = camera; draggingCameraAngle = 3;
				}
			}

			if (draggingCamera == camera && draggingCameraAngle == -1) {
				camera.position += (transformedMouse - dragStart) * Vector2.NegY * 20f;
				dragStart = transformedMouse;
			}

			if (!newSelectedCamera && !blockMouse && Mouse.JustLeft && Rect.FromSize(camera.position.x / 20f, -camera.position.y / 20f, cameraSizeTiles.x, -cameraSizeTiles.y).Inside(transformedMouse)) {
				newSelectedCamera = true;
				selectedCamera = camera;
				draggingCamera = camera;
				draggingCameraAngle = -1;
				dragStart = transformedMouse;
			}
		}
		Program.gl.Disable(EnableCap.Blend);

		if (Mouse.JustLeft && !newSelectedCamera) {
			selectedCamera = null;
		}

		if (Input.JustPressed(Keybind.AddCamera)) {
			Room.data.cameras.Add(new RoomData.Camera() {
				position = (transformedMouse * Vector2.NegY - cameraSizeTiles * 0.5f) * 20f,
			});
			selectedCamera = Room.data.cameras[^1];
		}

		if (Input.JustPressed(Keybind.Delete) && selectedCamera != null) {
			if (Room.data.cameras.Count == 1) {
				PopupManager.Add(new InfoPopup("Cannot delete last camera"));
			}
			else {
				Room.data.cameras.Remove(selectedCamera);
				selectedCamera = null;
			}
		}
	}

	private static void UpdateNotCameraTab() {
		if (!showObjects) return;

		Program.gl.Enable(EnableCap.Blend);
		foreach (RoomData.Camera camera in Room.data.cameras) {
			Vector2 center = camera.position / 20f + cameraSizeTiles * 0.5f;
			Immediate.Color(0.0f, 1.0f, 0.0f);
			UI.StrokeRect(Rect.FromSize(camera.position.x / 20f, -camera.position.y / 20f, cameraSizeTiles.x, -cameraSizeTiles.y));
			UI.StrokeRect(Rect.FromSize(center.x - cameraSizeSmall.x * 0.5f, -center.y - cameraSizeSmall.y * 0.5f, cameraSizeSmall.x, cameraSizeSmall.y));
		}
		Program.gl.Disable(EnableCap.Blend);
	}

	private static void DrawWater(bool border) {
		if (border) {
			Rect water = new Rect(roomRect.x0, roomRect.y0, roomRect.x1, roomRect.y0 + Room.data.waterHeight + 0.5f);
			Immediate.Color(0f, 0f, 0.5f, 1f);
			UI.Line(water.x0, water.y1, water.x1, water.y1);
			return;
		}

		Program.gl.Enable(EnableCap.Blend);
		Immediate.Color(0f, 0f, 0.5f, 0.5f);
		foreach (RoomVisuals.WaterSpot spot in Room.visuals.water) {
			Rect waterRect = Rect.FromSize(roomRect.x0 + spot.pos.x / 20f, roomRect.y0 + spot.pos.y / 20f, spot.size.x / 20f, spot.size.y / 20f);
			UI.FillRect(waterRect);
		}
		Program.gl.Disable(EnableCap.Blend);
	}

	private static void DrawGrid() {
		float gridStep = MathF.Max(cameraScale / 32f, 1f);
		gridStep = MathF.Pow(2, MathF.Ceiling(MathF.Log2(gridStep - 0.01f)));

		Immediate.Begin(Immediate.PrimitiveType.LINES);
		for (float x = roomRect.x0; x < roomRect.x1; x += gridStep) {
			Immediate.Vertex(x, roomRect.y0);
			Immediate.Vertex(x, roomRect.y1);
		}
		for (float y = roomRect.y0; y < roomRect.y1; y += gridStep) {
			Immediate.Vertex(roomRect.x0, y);
			Immediate.Vertex(roomRect.x1, y);
		}
		Immediate.End();
	}

	public static void Draw() {
		if (Input.JustPressed(Keybind.OpenTutorial)) {
			PopupManager.Add(new MarkdownPopup("docs/FloodForge-docs/docs/droplet.md"));
		}

		if (Input.JustPressed(Keybind.Undo)) {
			dropletHistory.Undo();
		}
		if (Input.JustPressed(Keybind.Redo)) {
			dropletHistory.Redo();
		}

		hoverText = "";

		if (!Mouse.Left && !Mouse.Right) {
			if (Input.JustPressed(Keybind.Tab1)) { currentTab = EditorTab.Details;  selectionState = SelectionState.NotSelecting; }
			if (Input.JustPressed(Keybind.Tab2)) currentTab = EditorTab.Geometry;
			if (Input.JustPressed(Keybind.Tab3)) { currentTab = EditorTab.Camera;  selectionState = SelectionState.NotSelecting; }
		}

		UpdateCamera();
		Profiler.Debug.AddProfilerMessage($"camScale: {DropletWindow.cameraScale}; camPos: x={DropletWindow.cameraOffset.x},y={DropletWindow.cameraOffset.y};");

		Immediate.LoadIdentity();
		Immediate.Ortho(cameraOffset.x, cameraOffset.y, cameraScale * Main.screenBounds.x, cameraScale * Main.screenBounds.y);

		trashCanRect = Rect.FromSize(-Main.screenBounds.x + 0.01f, -Main.screenBounds.y + 0.01f, 0.1f, 0.1f);

		{
			Immediate.Color(Themes.Grid);
			float gridStep = MathF.Max(cameraScale / 16f, 1f);
			gridStep = MathF.Pow(2f, MathF.Ceiling(MathF.Log2(gridStep - 0.01f)));
			Vector2 offset = (cameraOffset / gridStep).Rounded() * gridStep;
			Vector2 extraOffset = new Vector2((Main.screenBounds.x - 1f) * gridStep * 16f % gridStep, 0f);
			Vector2 gridScale = gridStep * 16f * Main.screenBounds;

			Immediate.Begin(Immediate.PrimitiveType.LINES);
			for (float x = -gridScale.x + offset.x; x < gridScale.x + offset.x; x += gridStep) {
				Immediate.Vertex(x + extraOffset.x, -cameraScale * Main.screenBounds.y + offset.y + extraOffset.y - gridStep);
				Immediate.Vertex(x + extraOffset.x, cameraScale * Main.screenBounds.y + offset.y + extraOffset.y + gridStep);
			}
			for (float y = -gridScale.y + offset.y; y < gridScale.y + offset.y; y += gridStep) {
				Immediate.Vertex(-cameraScale * Main.screenBounds.x + offset.x + extraOffset.x - gridStep, y + extraOffset.y);
				Immediate.Vertex(cameraScale * Main.screenBounds.x + offset.x + extraOffset.x + gridStep, y + extraOffset.y);
			}
			Immediate.End();
		}

		roomRect = Rect.FromSize(0f, 0f, Room.width, -Room.height);
		Immediate.Color(Themes.RoomAir);
		UI.FillRect(roomRect);

		Immediate.Color(Color.Lerp(Themes.RoomAir, Themes.RoomSolid, 0.25f));

		if (Settings.DropletGridVisibility.value == Settings.STDropletGridVisibility.Air) {
			DrawGrid();
		}

		Immediate.Begin(Immediate.PrimitiveType.QUADS);
		for (int x = 0; x < Room.width; x++) {
			for (int y = 0; y < Room.height; y++) {
				float x0 = roomRect.x0 + x;
				float y0 = roomRect.y1 - y;
				float x1 = x0 + 1;
				float y1 = y0 - 1;

				if ((Room.GetTile(x, y) & Room.FLAG_BACKGROUND_SOLID) > 0) {
					Immediate.Vertex(x0, y0);
					Immediate.Vertex(x1, y0);
					Immediate.Vertex(x1, y1);
					Immediate.Vertex(x0, y1);
				}
			}
		}
		Immediate.End();

		if (!Room.data.waterInFront && Room.data.waterHeight != -1) {
			DrawWater(false);
		}

		Profiler.MarkPoint("preGeo");

		Immediate.Begin(Immediate.PrimitiveType.QUADS);
		for (int x = 0; x < Room.width; x++) {
			for (int y = 0; y < Room.height; y++) {
				float x0 = roomRect.x0 + x;
				float y0 = roomRect.y1 - y;
				float x1 = x0 + 1;
				float y1 = y0 - 1;
				uint geo = Room.GetTile(x, y);

				// Solid Blocks
				if ((geo % 16) == 1) {
					Immediate.Color(Themes.RoomSolid);
					Immediate.Vertex(x0, y0);
					Immediate.Vertex(x1, y0);
					Immediate.Vertex(x1, y1);
					Immediate.Vertex(x0, y1);
				}
				// Platforms
				else if ((geo % 16) == 3) {
					Immediate.Color(Themes.RoomPlatform);
					Immediate.Vertex(x0, y0);
					Immediate.Vertex(x1, y0);
					Immediate.Vertex(x1, y0 - 0.5f);
					Immediate.Vertex(x0, y0 - 0.5f);
				}
				// Slopes
				else if ((geo % 16) == 2) {
					uint type = (Room.GetTile(x, y) & (Room.FLAG_SLOPE_1 | Room.FLAG_SLOPE_2)) / Room.FLAG_SLOPE_1;
					Immediate.Color(Themes.RoomSolid);

					if (type == 0) {
						Immediate.Vertex(x0, y1);
						Immediate.Vertex(x1, y0);
						Immediate.Vertex(x0, y0);
						Immediate.Vertex(x0, y1);
					}
					else if (type == 1) {
						Immediate.Vertex(x0, y0);
						Immediate.Vertex(x1, y1);
						Immediate.Vertex(x0, y1);
						Immediate.Vertex(x0, y0);
					}
					else if (type == 2) {
						Immediate.Vertex(x0, y0);
						Immediate.Vertex(x1, y0);
						Immediate.Vertex(x1, y1);
						Immediate.Vertex(x0, y0);
					}
					else if (type == 3) {
						Immediate.Vertex(x0, y1);
						Immediate.Vertex(x1, y0);
						Immediate.Vertex(x1, y1);
						Immediate.Vertex(x0, y1);
					}
				}
				// Shortcut Entrances
				else if ((geo % 16) == 4) {
					Immediate.Color(Themes.RoomShortcutEntrance);
					Immediate.Vertex(x0, y0);
					Immediate.Vertex(x1, y0);
					Immediate.Vertex(x1, y1);
					Immediate.Vertex(x0, y1);
				}

				// Vertical Poles
				if ((geo & 16) > 0) {
					Immediate.Color(Themes.RoomPole);
					Immediate.Vertex(x0 + 0.4f, y0);
					Immediate.Vertex(x1 - 0.4f, y0);
					Immediate.Vertex(x1 - 0.4f, y1);
					Immediate.Vertex(x0 + 0.4f, y1);
				}
				// Horizontal Poles
				if ((geo & Room.FLAG_HORIZONTAL_POLE) > 0) {
					Immediate.Color(Themes.RoomPole);
					Immediate.Vertex(x0, y0 - 0.4f);
					Immediate.Vertex(x1, y0 - 0.4f);
					Immediate.Vertex(x1, y1 + 0.4f);
					Immediate.Vertex(x0, y1 + 0.4f);
				}
			}
		}
		Immediate.End();

		Profiler.MarkPoint("Geo");

		Program.gl.Enable(EnableCap.Blend);
		Immediate.UseTexture(GeometryTexture);
		Immediate.Begin(Immediate.PrimitiveType.QUADS);

		for (int x = 0; x < Room.width; x++) {
			for (int y = 0; y < Room.height; y++) {
				float x0 = roomRect.x0 + x;
				float y0 = roomRect.y1 - y - 1;
				float x1 = x0 + 1;
				float y1 = y0 + 1;
				uint geo = Room.GetTile(x, y);

				if ((geo & 15) == 4) {
					Immediate.Color(Themes.RoomShortcutRoom);
					if ((Room.GetTile(x, y + 1) & Room.FLAG_SHORTCUT) > 0) {
						UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0f, 0.125f, 0.125f));
					}
					else if ((Room.GetTile(x - 1, y) & Room.FLAG_SHORTCUT) > 0) {
						UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0f, 0.25f, 0.125f));
					}
					else if ((Room.GetTile(x + 1, y) & Room.FLAG_SHORTCUT) > 0) {
						UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0f, 0.375f, 0.125f));
					}
					else if ((Room.GetTile(x, y - 1) & Room.FLAG_SHORTCUT) > 0) {
						UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0f, 0.5f, 0.125f));
					}
					else {
						UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0.125f, 0.25f, 0.25f));
					}
				}
				else if ((geo & Room.FLAG_ROOM_EXIT) > 0) {
					Immediate.Color(Themes.RoomShortcutRoom);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0.375f, 0.125f, 0.5f));
				}
				else if ((geo & Room.FLAG_SHORTCUT) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0.125f, 0.125f, 0.25f));
				}

				if ((geo & Room.FLAG_DEN) > 0) {
					Immediate.Color(Themes.RoomShortcutDen);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0.375f, 0.25f, 0.5f));
				}
				if ((geo & Room.FLAG_SCAVENGER_DEN) > 0) {
					Immediate.Color(Themes.RoomShortcutDen);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0.375f, 0.375f, 0.5f));
				}
				if ((geo & Room.FLAG_WACK_A_MOLE_HOLE) > 0) {
					Immediate.Color(Themes.RoomShortcutDen);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0.375f, 0.5f, 0.5f));
				}
				if ((geo & Room.FLAG_GARBAGE_WORM_HOLE) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0.125f, 0.375f, 0.25f));
				}
				if ((geo & Room.FLAG_WORMGRASS) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0.25f, 0.375f, 0.375f));
				}
				if ((geo & Room.FLAG_BATFLY_HIVE) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0.25f, 0.5f, 0.375f));
				}
				if ((geo & Room.FLAG_WATERFALL) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0.125f, 0.5f, 0.25f));
				}
				if ((geo & Room.FLAG_ROCK) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0.25f, 0.25f, 0.375f));
				}
				if ((geo & Room.FLAG_SPEAR) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0.25f, 0.125f, 0.375f));
				}
			}
		}
		Immediate.End();
		Immediate.UseTexture(null);
		Profiler.MarkPoint("Tiles");

		if (Room.data.waterHeight != -1) {
			if (Room.data.waterInFront) {
				DrawWater(false);
			}

			DrawWater(true);
		}

		Program.gl.Disable(EnableCap.Blend);

		if (Settings.DropletGridVisibility.value == Settings.STDropletGridVisibility.All) {
			Immediate.Color(Color.Lerp(Themes.RoomAir, Themes.RoomSolid, 0.75f));
			DrawGrid();
		}

		Immediate.Color(Themes.RoomBorder);
		UI.StrokeRect(roomRect);
		if (showResize) {
			UI.StrokeRect(Rect.FromSize(resizeOffset.x, -resizeOffset.y, resizeSize.x, -resizeSize.y));
		}

		transformedMouse = Mouse.Pos * cameraScale + cameraOffset;
		lastMouseTile = mouseTile;
		mouseTile = new Vector2i(
			Mathf.FloorToInt(Mouse.X * cameraScale + cameraOffset.x),
			-Mathf.CeilToInt(Mouse.Y * cameraScale + cameraOffset.y)
		);

		blockMouse = Mouse.Y >= Main.screenBounds.y - topBarHeight || Mouse.X >= Main.screenBounds.x - sideBarWidth || Mouse.Disabled;

		if (currentTab == EditorTab.Details) {
			UpdateDetailsTab();
		}
		else {
			UpdateNotDetailsTab();
		}
		if (currentTab == EditorTab.Geometry) {
			UpdateGeometryTab();
		}
		if (currentTab == EditorTab.Camera) {
			UpdateCameraTab();
		}
		else {
			UpdateNotCameraTab();
		}

		Immediate.LoadIdentity();
		Immediate.Ortho(-1f * Main.screenBounds.x, 1f * Main.screenBounds.x, -1f * Main.screenBounds.y, 1f * Main.screenBounds.y, 0f, 1f);

		Rect sidebar = new Rect(Main.screenBounds.x - sideBarWidth, Main.screenBounds.y - topBarHeight, Main.screenBounds.x, -Main.screenBounds.y);
		Immediate.Color(Themes.Popup);
		UI.FillRect(sidebar);
		Immediate.Color(Themes.Border);
		UI.Line(sidebar.x0, sidebar.y0, sidebar.x0, sidebar.y1);

		if (currentTab == EditorTab.Geometry) {
			GeometryTool[] tools = [.. GeometryTool.All];

			int i = 0;
			foreach (GeometryTool tool in GeometryTool.All) {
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
					selectedTool = tool;
				}
				if (response.hovered) {
					hoverText = tool.Id;
				}

				i++;
			}
		}
		else if (currentTab == EditorTab.Details) {
			bool hasWater = Room.data.waterHeight != -1;

			if (UI.CheckBox(Rect.FromSize(sidebar.x0 + 0.01f, sidebar.y1 - 0.06f, 0.05f, 0.05f), ref Room.data.enclosedRoom)) 
				dropletHistory.Apply(new VariableChange<bool>(!Room.data.enclosedRoom, Room.data.enclosedRoom, b => Room.data.enclosedRoom = b));

			if (UI.CheckBox(Rect.FromSize(sidebar.x0 + 0.01f, sidebar.y1 - topBarHeight, 0.05f, 0.05f), ref hasWater))
				dropletHistory.Apply(new VariableChange<int>(Room.data.waterHeight, hasWater ? Room.height / 2 : -1, h => {
					Room.data.waterHeight = h;
					Room.visuals.waterNeedsRefresh = true;
					Room.visuals.Refresh();
				}));

			if (UI.CheckBox(Rect.FromSize(sidebar.x0 + 0.01f, sidebar.y1 - 0.18f, 0.05f, 0.05f), ref Room.data.waterInFront))
				dropletHistory.Apply(new VariableChange<bool>(!Room.data.waterInFront, Room.data.waterInFront, b => Room.data.waterInFront = b));

			if (!hasWater) {
				Room.data.waterHeight = -1;
			}
			else if (Room.data.waterHeight == -1) {
				Room.data.waterHeight = Room.height / 2;
				Room.visuals.waterNeedsRefresh =true;
				Room.visuals.Refresh();
			}

			Immediate.Color(Color.White);
			UI.font.Write("Enclosed Room", sidebar.x0 + 0.07f, sidebar.y1 - 0.035f, 0.03f, Font.Align.MiddleLeft);
			UI.font.Write("Water", sidebar.x0 + 0.07f, sidebar.y1 - 0.095f, 0.03f, Font.Align.MiddleLeft);
			UI.font.Write("Water in Front", sidebar.x0 + 0.07f, sidebar.y1 - 0.155f, 0.03f, Font.Align.MiddleLeft);

			float barY = sidebar.y1 - 0.19f;
			Immediate.Color(Themes.Border);
			UI.Line(sidebar.x0, barY, sidebar.x1, barY);

			float currentButtonY = barY - 0.06f;

			foreach (KeyValuePair<string, Func<DevObject>> pair in DevObjects.objectFactories) {
				string key = pair.Key;
				Func<DevObject> factoryMethod = pair.Value;

				if (UI.TextButton($"Add {key}", Rect.FromSize(sidebar.x0 + 0.01f, currentButtonY, 0.39f, 0.05f))) {
					DevObject newObject = factoryMethod();
					Room.data.objects.Add(newObject);
					dropletHistory.Apply(new ObjectAddChange(Room, newObject, true));

					if (newObject is TerrainHandleObject) Room.visuals.terrainNeedsRefresh = true;
					if (newObject is AirPocketObject) Room.visuals.waterNeedsRefresh = true;
				}

				currentButtonY -= 0.06f;
			}

			if (trashCanState > 0) {
				Immediate.Color(trashCanState == 2 ? Color.Red : Color.White);
				UI.StrokeRect(trashCanRect);
				UI.font.Write("Trash", -Main.screenBounds.x + 0.06f, -Main.screenBounds.y + 0.13f, 0.03f, Font.Align.MiddleCenter);
			}
		}

		Rect tabPositions = new Rect(-Main.screenBounds.x, Main.screenBounds.y - 0.06f, Main.screenBounds.x, Main.screenBounds.y - topBarHeight);
		Immediate.Color(Themes.Popup);
		UI.FillRect(tabPositions);
		Immediate.Color(Themes.Border);
		UI.Line(tabPositions.x0, tabPositions.y0, tabPositions.x1, tabPositions.y0);

		Vector2 tabPosition = new Vector2(-Main.screenBounds.x + 0.01f, Main.screenBounds.y - topBarHeight);
		float tabHeight = 0.05f;
		foreach (EditorTab tab in EditorTab.All) {
			float tabWidth = MathF.Max(0.15f, UI.font.Measure(tab.Id, 0.03f).x + 0.04f);
			Rect tabRect = Rect.FromSize(tabPosition, new Vector2(tabWidth, tabHeight));
			bool hovered = tabRect.Inside(Mouse.Pos) && !menuItems.Hovered();
			bool selected = tab == currentTab;

			if (selected || hovered) {
				Immediate.Color(Themes.PopupHeader);
				UI.FillRect(tabRect);
			}

			Immediate.Color(selected ? Themes.BorderHighlight : Themes.Border);
			UI.StrokeRect(tabRect);

			if (selected || hovered) {
				Immediate.Color(Themes.PopupHeader);
				UI.Line(tabRect.x0, tabRect.y0, tabRect.x1, tabRect.y0);
			}

			Immediate.Color(selected ? Themes.TextHighlight : Themes.Text);
			UI.font.Write(tab.Id, tabPosition.x + 0.02f, tabPosition.y + 0.04f, 0.03f);

			if (hovered && Mouse.JustLeft) {
				currentTab = tab;
				selectionState = SelectionState.NotSelecting;
			}

			tabPosition.x += tabWidth + 0.01f;
		}

		if (hoverText.Length != 0) {
			float width = UI.font.Measure(hoverText, 0.03f).x;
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
			UI.font.Write(hoverText, hoverRect.x0 + 0.01f, hoverRect.CenterY, 0.03f, Font.Align.MiddleLeft);
			Immediate.Color(Themes.Border);
			UI.StrokeRect(hoverRect);
		}

		menuItems.Draw();
	}

	public static void Backup() {
		backupGeometry = new uint[Room.width * Room.height];
		for (int i = 0; i < Room.width * Room.height; i++) {
			backupGeometry[i] = Room.geometry[i];
		}
		backupWaterHeight = Room.data.waterHeight;
		backupWaterInFront = Room.data.waterInFront;
		backupEnclosedRoom = Room.data.enclosedRoom;
		backupWidth = Room.width;
		backupHeight = Room.height;
		backupCameras = [.. Room.data.cameras.Select(x => new RoomData.Camera() { position = x.position, angles = [ ..x.angles ] })];
		backupObjects = [.. Room.data.objects.Select(x => x.Clone())];
	}

	public static void Reset() {
		dropletHistory.Clear();
		if (backupGeometry == null) return;

		if (Room.width != backupWidth || Room.height != backupHeight) {
			Room.geometry = new uint[backupWidth * backupHeight];
		}
		Room.width = backupWidth;
		Room.height = backupHeight;
		Room.data.waterHeight = backupWaterHeight;
		Room.data.waterInFront = backupWaterInFront;
		Room.data.enclosedRoom = backupEnclosedRoom;
		Room.data.cameras = [.. backupCameras.Select(x => new RoomData.Camera() { position = x.position, angles = [ ..x.angles ] })];
		Room.data.objects = [.. backupObjects.Select(x => x.Clone())];
		Room.valid = true;

		for (int i = 0; i < backupWidth * backupHeight; i++) {
			Room.geometry[i] = backupGeometry[i];
		}

		backupGeometry = null;
		Room.RegenerateGeometry();
		Room.visuals.terrainNeedsRefresh = true;
		Room.visuals.waterNeedsRefresh = true;
		Room.visuals.Refresh();
	}

	public static void LoadRoom(Room room, Vector2 relativeCamPosition) {
		dropletHistory.Clear();
		Room = room;

		Backup();
		Room.visuals.terrainNeedsRefresh = true;
		Room.visuals.waterNeedsRefresh = true;
		if (Main.mode == Mode.Droplet) {
			if (Settings.DropletKeepRelativePosition) {
				cameraOffset = targetCameraPan = relativeCamPosition - room.Position;
				targetCameraScale = cameraScale = WorldWindow.cameraScale;
			}
			else {
				cameraOffset = targetCameraPan = new Vector2(Room.width * 0.5f, -Room.height * 0.5f);
				targetCameraScale = cameraScale = 40f;
			}
		}
	}

	private static void SaveGeometry() {
		Backup();
		Room.visuals.terrainNeedsRefresh = true;
		Room.visuals.waterNeedsRefresh = true;
		Room.visuals.Refresh();
		lastSavedChange = dropletHistory.Last;
	}

	public static void ExportGeometry() { // REVIEW - move this into Room class? Alternatively, move geometry file loading & exporting into a Utils class?
		string geoPath = PathUtil.FindOrAssumeFile(WorldWindow.region.exportRoomsPath, WorldWindow.region.roomFilesLowerCase switch  { null => Room.name, true => Room.name.ToLowerInvariant(), false => Room.name.ToUpperInvariant() } + ".txt");
		if (Room.path.IsNullOrEmpty())
			Room.path = geoPath;
		Logger.Info($"exporting {Room.name} room geometry to path: {geoPath}");
		if (geoPath.IsNullOrEmpty() || Room.name.StartsWith("GATE")) {
			Logger.Info($"{(geoPath.IsNullOrEmpty() ? "geoPath null; " : "")}{(Room.name.StartsWith("GATE") ? "gate; " : "")}Trying to use path: {Room.path.Split("Rain World")[^1]}");
			geoPath = Room.path;
		}
		FloodForge.Backup.File(geoPath);

		StringBuilder geo = new StringBuilder();

		geo.AppendLine(Room.name);
		geo.Append($"{Room.width}*{Room.height}");
		if (Room.data.waterHeight != -1) {
			geo.Append($"|{Room.data.waterHeight}|{(Room.data.waterInFront ? "1" : "0")}");
		}
		geo.Append("\n");
		geo.AppendLine("0.0000*1.0000|0|0");

		for (int i = 0; i < Room.data.cameras.Count; i++) {
			if (i > 0) geo.Append("|");
			geo.Append($"{Mathf.RoundToInt(Room.data.cameras[i].position.x)},{Mathf.RoundToInt(Room.data.cameras[i].position.y)}");
		}
		geo.Append("\n");

		geo.AppendLine($"Border: {(Room.data.enclosedRoom ? "Solid" : "Passable")}");

		for (int x = 0; x < Room.width; x++) {
			for (int y = 0; y < Room.height; y++) {
				uint tile = Room.GetTile(x, y);
				if ((tile & Room.FLAG_ROCK) > 0) geo.Append($"0,{x + 1},{y + 1}|");
				if ((tile & Room.FLAG_SPEAR) > 0) geo.Append($"1,{x + 1},{y + 1}|");
			}
		}
		geo.Append("\n\n\n\n0\n\n");

		for (int x = 0; x < Room.width; x++) {
			for (int y = 0; y < Room.height; y++) {
				uint tile = Room.GetTile(x, y);
				geo.Append(tile % 16);

				if ((tile & Room.FLAG_VERTICAL_POLE) > 0)     geo.Append(",1");
				if ((tile & Room.FLAG_HORIZONTAL_POLE) > 0)     geo.Append(",2");
				if ((tile & Room.FLAG_ROOM_EXIT) > 0)     geo.Append(",4");
				if ((tile & Room.FLAG_SHORTCUT) > 0)    geo.Append(",3");
				if ((tile & Room.FLAG_DEN) > 0)    geo.Append(",5");
				if ((tile & Room.FLAG_BACKGROUND_SOLID) > 0)    geo.Append(",6");
				if ((tile & Room.FLAG_SCAVENGER_DEN) > 0)   geo.Append(",12");
				if ((tile & Room.FLAG_WACK_A_MOLE_HOLE) > 0)   geo.Append(",9");
				if ((tile & Room.FLAG_GARBAGE_WORM_HOLE) > 0)  geo.Append(",10");
				if ((tile & Room.FLAG_WORMGRASS) > 0)  geo.Append(",11");
				if ((tile & Room.FLAG_BATFLY_HIVE) > 0)  geo.Append(",7");
				if ((tile & Room.FLAG_WATERFALL) > 0) geo.Append(",8");

				geo.Append("|");
			}
		}
		geo.Append("\n");

		string cameraAnglesLine = "camera angles:";
		bool nonZeroAnglesDetected = false;
		for (int i = 0; i < Room.data.cameras.Count; i++) {
			if (i > 0) cameraAnglesLine += "|";
			RoomData.Camera c = Room.data.cameras[i];

			static string FormatAngle(Vector2 ang) {
				return $"{MathF.Atan2(ang.x, ang.y) * (180f / Mathf.PI):F4},{ang.Length:F4}";
			}

			if (!nonZeroAnglesDetected)
				foreach (Vector2 angle in c.angles)
					nonZeroAnglesDetected |= angle != Vector2.Zero;
			
			cameraAnglesLine += $"{FormatAngle(c.angles[0])};{FormatAngle(c.angles[1])};{FormatAngle(c.angles[2])};{FormatAngle(c.angles[3])}";
		}
		if (nonZeroAnglesDetected)
			geo.Append($"{cameraAnglesLine}\n");

		File.WriteAllText(geoPath, geo.ToString());

		Room.fileModified = false;
		Backup();
		Room.visuals.terrainNeedsRefresh = true;
		Room.visuals.waterNeedsRefresh = true;
		Room.visuals.Refresh();

		string? settingsPath = PathUtil.FindFile(WorldWindow.region.exportRoomsPath, Room.name + "_settings.txt");
		FloodForge.Backup.File(settingsPath);

		string before = "";
		string placedObjectsLine = "";
		string after = "";

		if (settingsPath != null) {
			bool isBefore = true;
			foreach (string line in File.ReadLines(settingsPath)) {
				if (line.StartsWith("PlacedObjects:")) {
					placedObjectsLine = line;
					isBefore = false;
				}
				else {
					if (isBefore) before += line + "\n";
					else after += line + "\n";
				}
			}
		}

		{
			StringBuilder output = new StringBuilder();
			string data = placedObjectsLine.Contains(' ') ? placedObjectsLine[(placedObjectsLine.IndexOf(' ') + 1)..] : "";
			string[] poData = data.Split([", "], StringSplitOptions.RemoveEmptyEntries);

			Dictionary<string, Queue<ISaveableObject>> objectQueues = DevObjects.objectFactories.Keys.ToDictionary(key => key, _ => new Queue<ISaveableObject>());
			IEnumerable<IGrouping<string, ISaveableObject>> activeObjects = Room.data.objects
				.OfType<ISaveableObject>()
				.GroupBy(obj => obj.SaveKey);

			foreach (IGrouping<string, ISaveableObject> group in activeObjects) {
				if (objectQueues.TryGetValue(group.Key, out Queue<ISaveableObject>? queue)) {
					foreach (ISaveableObject obj in group) {
						queue.Enqueue(obj);
					}
				} else {
					objectQueues[group.Key] = new Queue<ISaveableObject>(group);
				}
			}

			foreach (string po in poData) {
				if (string.IsNullOrWhiteSpace(po)) continue;
				string currentOutputState = output.ToString();

				try {
					int start = po.IndexOf('<');
					int next = po.IndexOf('>', start);
					int end = po.IndexOf('>', next + 1);
					string last = po[(end + 2)..];
					string[] splits = last.Split('~');

					int separatorIdx = po.IndexOf('>');
					string prefix = separatorIdx != -1 ? po[..separatorIdx] : po;

					bool isKnownType = DevObjects.objectFactories.ContainsKey(prefix);
					if (isKnownType) {
						if (objectQueues.TryGetValue(prefix, out Queue<ISaveableObject>? queue) && queue.Count > 0) {
							output.Append(queue.Dequeue().Save(splits));
							output.Append(", ");
						}
					} else {
						output.Append(po);
						output.Append(", ");
					}
				} catch {
					output.Clear();
					output.Append(currentOutputState).Append(po).Append(", ");
					Logger.Info($"Failed when outputting po '{po}'");
				}
			}

			foreach (Queue<ISaveableObject> queue in objectQueues.Values) {
				while (queue.Count > 0) {
					output.Append(queue.Dequeue().Save([]));
					output.Append(", ");
				}
			}

			placedObjectsLine = output.ToString();
		}

		settingsPath ??= PathUtil.Combine(WorldWindow.region.exportRoomsPath, Room.name + "_settings.txt");
		using StreamWriter sw = new StreamWriter(settingsPath);
		sw.Write(before);
		if (!string.IsNullOrEmpty(placedObjectsLine)) {
			sw.Write("PlacedObjects: " + placedObjectsLine + "\n");
		}
		sw.Write(after);
	}

	private static bool ValidSlopePos(uint geo, int xInTile, int yInTile) {
		if (xInTile < 0 || xInTile > 19 || yInTile < 0 || yInTile > 19)
			return false;
		uint slopeType = (geo & (Room.FLAG_SLOPE_1 | Room.FLAG_SLOPE_2)) / Room.FLAG_SLOPE_1;
		return slopeType switch {
			0 => 19 - xInTile > yInTile,
			1 => 19 - xInTile > 19 - yInTile,
			2 => xInTile > yInTile,
			3 => xInTile > 19 - yInTile,
			_ => false
		};
	}

	private static void SetPixel(byte[] data, int index, byte r, byte g, byte b) {
		data[index] = r;
		data[index + 1] = g;
		data[index + 2] = b;
	}

	// NOTE - Shortcut dots don't seem to line up properly - this may be a result of cangles
	private static byte[] RenderCamera(RoomData.Camera camera) {
		byte[] image = new byte[CameraTextureWidth * CameraTextureHeight * 3];

		for(int i = 0; i < image.Length; i++) {
			image[i] = 255;
		}

		int firstTilePositionX = Mathf.FloorToInt(camera.position.x / 20) - 1;
		int firstTilePositionY = Mathf.FloorToInt(camera.position.y / 20) - 1;
		int lastTilePositionX = Mathf.CeilToInt((camera.position.x + CameraTextureWidth) / 20);
		int lastTilePositionY = Mathf.CeilToInt((camera.position.y + CameraTextureHeight) / 20);

		for(int y = firstTilePositionY; y <= lastTilePositionY; y++) {
			for(int x = firstTilePositionX; x <= lastTilePositionX; x++) {
				uint tileType = Room.GetTile(x, y, true);
				float offsetX = camera.position.x;
				float offsetY = camera.position.y;
				int pixelOffsetX = Mathf.FloorToInt(offsetX);
				int pixelOffsetY = Mathf.FloorToInt(offsetY);

				if ((tileType % 16) == 1) {
					for (int tileY = 0; tileY < 20; tileY++) {
						int pixelYPos = y * 20 - pixelOffsetY + tileY;
						for (int tileX = 0; tileX < 20; tileX++) {
							int pixelXPos = x * 20 - pixelOffsetX + tileX;

							if (pixelXPos >= 0 && pixelXPos < CameraTextureWidth && pixelYPos >= 0 && pixelYPos < CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * CameraTextureWidth) * 3;
								if (tileX == 0 || tileY == 0) {
									SetPixel(image, index, 151, 0, 0);
								}
								else if (tileX == 19 || tileY == 19) {
									SetPixel(image, index, 91, 0, 0);
								}
								else {
									SetPixel(image, index, 121, 0, 0);
								}
							}
						}
					}
				}
				else if ((tileType % 16) == 4) {
					for (int tileY = 0; tileY < 20; tileY++) {
						int pixelYPos = y * 20 - pixelOffsetY + tileY;
						for (int tileX = 0; tileX < 20; tileX++) {
							int pixelXPos = x * 20 - pixelOffsetX + tileX;

							if (pixelXPos >= 0 && pixelXPos < CameraTextureWidth && pixelYPos >= 0 && pixelYPos < CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * CameraTextureWidth) * 3;
								if (tileX == 0 || tileY == 0) {
									SetPixel(image, index, 155, 0, 0);
								}
								else if (tileX == 19 || tileY == 19) {
									SetPixel(image, index, 95, 0, 0);
								}
								else if (tileX < 8 || tileX > 12 || tileY < 8 || tileY > 12) {
									SetPixel(image, index, 125, 0, 0);
								}
							}
						}
					}
				}
				else if ((tileType & Room.FLAG_BACKGROUND_SOLID) > 0) {
					for (int tileY = 0; tileY < 20; tileY++) {
						int pixelYPos = y * 20 - pixelOffsetY + tileY;
						for (int tileX = 0; tileX < 20; tileX++) {
							int pixelXPos = x * 20 - pixelOffsetX + tileX;

							if (pixelXPos >= 0 && pixelXPos < CameraTextureWidth && pixelYPos >= 0 && pixelYPos < CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * CameraTextureWidth) * 3;
								if (tileX == 0 || tileY == 0) {
									SetPixel(image, index, 161, 0, 0);
								}
								else if (tileX == 19 || tileY == 19) {
									SetPixel(image, index, 101, 0, 0);
								}
								else {
									SetPixel(image, index, 131, 0, 0);
								}
							}
						}
					}
				}
				if ((tileType % 16) == 2) {
					for (int tileY = 0; tileY < 20; tileY++) {
						for (int tileX = 0; tileX < 20; tileX++) {
							int pixelYPos = y * 20 - pixelOffsetY + tileY;
							int pixelXPos = x * 20 - pixelOffsetX + tileX;
							if (pixelXPos >= 0 && pixelXPos < CameraTextureWidth && pixelYPos >= 0 && pixelYPos < CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * CameraTextureWidth) * 3;
								if (ValidSlopePos(tileType, tileX, tileY)) {
									if (!ValidSlopePos(tileType, tileX, tileY - 1) || !ValidSlopePos(tileType, tileX - 1, tileY)) {
										SetPixel(image, index, 151, 0, 0);
									}
									else if (!ValidSlopePos(tileType, tileX, tileY + 1) || !ValidSlopePos(tileType, tileX + 1, tileY)) {
										SetPixel(image, index, 91, 0, 0);
									}
									else {
										SetPixel(image, index, 121, 0, 0);
									}
								}
							}
						}
					}
				}
				if ((tileType & Room.FLAG_SHORTCUT) > 0 && (tileType % 16) != 4) {
					bool isBackgroundShortcut = (tileType & Room.FLAG_BACKGROUND_SOLID) > 0 && (tileType % 16) != 1;
					for (int tileY = 8; tileY < 12; tileY++) {
						for (int tileX = 8; tileX < 12; tileX++) {
							int pixelYPos = y * 20 - pixelOffsetY + tileY;
							int pixelXPos = x * 20 - pixelOffsetX + tileX;

							if (pixelXPos >= 0 && pixelXPos < CameraTextureWidth && pixelYPos >= 0 && pixelYPos < CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * CameraTextureWidth) * 3;
								if (!isBackgroundShortcut) {
									SetPixel(image, index, 31, 8, 0);
								}
								else {
									SetPixel(image, index, 51, 8, 0);
								}
							}
						}
					}
				}
				if ((tileType & Room.FLAG_VERTICAL_POLE) > 0) {
					for (int tileY = 0; tileY < 20; tileY++) {
						int pixelYPos = y * 20 - pixelOffsetY + tileY;
						for (int tileX = 8; tileX < 12; tileX++) {
							int pixelXPos = x * 20 - pixelOffsetX + tileX;

							if (pixelXPos >= 0 && pixelXPos < CameraTextureWidth && pixelYPos >= 0 && pixelYPos < CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * CameraTextureWidth) * 3;
								SetPixel(image, index, 95, 0, 0);
							}
						}
					}
				}
				if ((tileType & Room.FLAG_HORIZONTAL_POLE) > 0) {
					for (int tileY = 8; tileY < 12; tileY++) {
						int pixelYPos = y * 20 - pixelOffsetY + tileY;
						for (int tileX = 0; tileX < 20; tileX++) {
							int pixelXPos = x * 20 - pixelOffsetX + tileX;

							if (pixelXPos >= 0 && pixelXPos < CameraTextureWidth && pixelYPos >= 0 && pixelYPos < CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * CameraTextureWidth) * 3;
								SetPixel(image, index, 95, 0, 0);
							}
						}
					}
				}
				if ((tileType % 16) == 3) {
					for (int tileY = 0; tileY < 10; tileY++) {
						int pixelYPos = y * 20 - pixelOffsetY + tileY;
						for (int tileX = 0; tileX < 20; tileX++) {
							int pixelXPos = x * 20 - pixelOffsetX + tileX;

							if (pixelXPos >= 0 && pixelXPos < CameraTextureWidth && pixelYPos >= 0 && pixelYPos < CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * CameraTextureWidth) * 3;
								SetPixel(image, index, 95, 0, 0);
							}
						}
					}
				}
			}
		}
		return image;
	}

	public static bool Render(out string errorMessage) {
		bool success = true;
		errorMessage = "";
		SaveGeometry();
		string updateBaseText = "";
		if (WorldWindow.renderStatusPopup != null) {
			updateBaseText = WorldWindow.renderStatusPopup.GetText();
		}

		if (Room.data.cameras.Count <= 0) {
			errorMessage += "No cameras in room!\n";
			success = false;
		}
		List<(string imageID, byte[] image)> renderedImages = [];
		for (int i = 0; i < Room.data.cameras.Count; i++) {
			if (WorldWindow.renderStatusPopup != null) WorldWindow.renderStatusPopup?.UpdateText(updateBaseText + " " + (i + 1) + "/" + Room.data.cameras.Count);
			try {
				renderedImages.Add(new ($"_{i + 1}", RenderCamera(Room.data.cameras[i])));
			}
			catch (Exception e) {
				success = false;
				errorMessage += $"{e.Message}\n";
				break;
			}
		}
		if (Settings.UpdateRoomImagesOnExport)
			Room.renderedImages = [.. renderedImages];
		else {
			Logger.Info($"saving rendered images for room {Room.name}");
			foreach ((string imageID, byte[] image) in Room.renderedImages) {
				try {
					string imageOutputPath = Path.Combine("renderOutput", WorldWindow.region.acronym, $"{WorldExporter.GetFileName(Room.name)}{imageID}.png");
					Logger.Info($"    saving {imageOutputPath}");
					using Stream stream = File.OpenWrite(imageOutputPath);
					ImageWriter writer = new ImageWriter();
					writer.WritePng(image, Main.CameraTextureWidth, Main.CameraTextureHeight, ColorComponents.RedGreenBlue, stream);
				}
				catch (Exception ex) {
					Logger.Error("Exporting screen failed: " + ex.Message);
				}
			}
			Room.renderedImages = [];
		}
		return success;
	}

	private static void ExportProject(string path) {
		string fileName = Path.Combine(path, Room.name + ".txt");
		StringBuilder project = new StringBuilder();
		StringBuilder tlMatrix = new StringBuilder();

		project.Append("[");
		tlMatrix.Append("[");

		for (int x = -12; x < Room.width + 12; x++) {
			if (x != -12) {
				project.Append(", ");
				tlMatrix.Append(", ");
			}

			project.Append("[");
			tlMatrix.Append("[");
			for (int y = -3; y < Room.height + 5; y++) {
				if (y != -3) {
					project.Append(", ");
					tlMatrix.Append(", ");
				}

				uint geo = Room.GetTile(x, y);
				int solidA = 0;
				List<string> flags = [];

				if ((geo % 16) == 1) solidA = 1;
				else if ((geo % 16) == 3) solidA = 6;
				else if ((geo % 16) == 2) {
					solidA = 2 + ((geo & Room.FLAG_GARBAGE_WORM_HOLE) > 0 ? 1 : 0) + ((geo & Room.FLAG_SLOPE_1) > 0 ? 0 : 2);
				}
				else if ((geo % 16) == 4) {
					solidA = 7;
					flags.Add("4");
				}

				if ((geo & Room.FLAG_VERTICAL_POLE) > 0) flags.Add("2");
				if ((geo & Room.FLAG_HORIZONTAL_POLE) > 0) flags.Add("1");
				if ((geo & Room.FLAG_ROOM_EXIT) > 0) flags.Add("6");
				if ((geo & Room.FLAG_SHORTCUT) > 0) flags.Add("5");
				if ((geo & Room.FLAG_DEN) > 0) flags.Add("7");
				if ((geo & Room.FLAG_SCAVENGER_DEN) > 0) flags.Add("21");
				if ((geo & Room.FLAG_WACK_A_MOLE_HOLE) > 0) flags.Add("19");
				if ((geo & Room.FLAG_GARBAGE_WORM_HOLE) > 0) flags.Add("13");
				if ((geo & Room.FLAG_WORMGRASS) > 0) flags.Add("20");
				if ((geo & Room.FLAG_BATFLY_HIVE) > 0) flags.Add("3");
				if ((geo & Room.FLAG_WATERFALL) > 0) flags.Add("18");
				if ((geo & Room.FLAG_ROCK) > 0) flags.Add("9");
				if ((geo & Room.FLAG_SPEAR) > 0) flags.Add("10");

				project.Append($"[[{solidA}, [{string.Join(", ", flags)}]], ");
				project.Append($"[{((geo & Room.FLAG_BACKGROUND_SOLID) > 0 ? "1" : "0")}, []], ");
				project.Append("[0, []]]");

				tlMatrix.Append("[[#tp: \"default\", #Data: 0],[#tp: \"default\", #Data: 0],[#tp: \"default\", #Data: 0]]");
			}
			project.Append("]");
			tlMatrix.Append("]");
		}
		project.Append("]\n");
		tlMatrix.Append("]");

		project.AppendLine($"[#lastKeys: [], #Keys: [], #workLayer: 1, #lstMsPs: point(0, 0), #tlMatrix: {tlMatrix}, #defaultMaterial: \"Standard\", #toolType: \"material\", #toolData: \"Big Metal\", #tmPos: point(1, 1), #tmSavPosL: [], #specialEdit: 0]");
		project.AppendLine("[#lastKeys: [], #Keys: [], #lstMsPs: point(0, 0), #effects: [], #emPos: point(1, 1), #editEffect: 0, #selectEditEffect: 0, #mode: \"createNew\", #brushSize: 5]");
		project.AppendLine($"[#pos: point(0, 0), #rot: 0, #sz: point({Room.width}, {Room.height}), #col: 1, #Keys: [#m1: 0, #m2: 0, #w: 0, #a: 0, #s: 0, #d: 0, #r: 0, #f: 0, #z: 0, #m: 0], #lastKeys: [#m1: 0, #m2: 0, #w: 0, #a: 0, #s: 0, #d: 0, #r: 0, #f: 0, #z: 0, #m: 0], #lastTm: 0, #lightAngle: 180, #flatness: 1, #lightRect: rect(1000, 1000, -1000, -1000), #paintShape: \"pxl\"]");
		project.AppendLine($"[#timeLimit: 4800, #defaultTerrain: {(Room.data.enclosedRoom ? "1" : "0")}, #maxFlies: 10, #flySpawnRate: 50, #lizards: [], #ambientSounds: [], #music: \"NONE\", #tags: [], #lightType: \"Static\", #waterDrips: 1, #lightRect: rect(0, 0, 1040, 800), #Matrix: []]");
		project.AppendLine($"[#mouse: 1, #lastMouse: 0, #mouseClick: 0, #pal: 1, #pals: [[#detCol: color( 255, 0, 0 )]], #eCol1: 1, #eCol2: 2, #totEcols: 5, #tileSeed: 225, #colGlows: [0, 0], #size: point({Room.width + 24}, {Room.height + 8}), #extraTiles: [12, 3, 12, 5], #light: 1]");

		project.Append("[#cameras: [");
		for (int i = 0; i < Room.data.cameras.Count; i++) {
			if (i > 0) project.Append(", ");
			RoomData.Camera c = Room.data.cameras[i];
			project.Append($"point({c.position.x + 240.0f:F1}, {c.position.y + 60.0f:F1})"); // 240 = 12 * 20, 60 = 3 * 20 (the additional tile borders * 20)
		}
		project.Append("], #selectedCamera: 0, #quads: [");

		for (int i = 0; i < Room.data.cameras.Count; i++) {
			if (i > 0) project.Append(", ");
			RoomData.Camera c = Room.data.cameras[i];

			static string AngLen(Vector2 a) {
				return $"[{Math.Atan2(a.x, a.y) * (180.0 / Math.PI):F4}, {a.Length:F4}]";
			}

			project.Append($"[{AngLen(c.angles[0])}, {AngLen(c.angles[1])}, {AngLen(c.angles[2])}, {AngLen(c.angles[3])}]");
		}
		project.AppendLine("], #Keys: [#n: 0, #d: 0, #e: 0, #p: 0], #lastKeys: [#n: 0, #d: 0, #e: 0, #p: 0]]");

		project.AppendLine($"[#waterLevel: {Room.data.waterHeight}, #waterInFront: {(Room.data.waterInFront ? "1" : "0")}, #waveLength: 60, #waveAmplitude: 5, #waveSpeed: 10]");
		project.AppendLine("[#props: [], #lastKeys: [#w: 0, #a: 0, #s: 0, #d: 0, #L: 0, #n: 0, #m1: 0, #m2: 0, #c: 0, #z: 0], #Keys: [#w: 0, #a: 0, #s: 0, #d: 0, #L: 0, #n: 0, #m1: 0, #m2: 0, #c: 0, #z: 0], #workLayer: 1, #lstMsPs: point(0, 0), #pmPos: point(1, 1), #pmSavPosL: [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1], #propRotation: 0, #propStretchX: 1, #propStretchY: 1, #propFlipX: 1, #propFlipY: 1, #depth: 0, #color: 0]");

		File.WriteAllText(fileName, project.ToString());

		if (!Settings.RainedPath.value.IsNullOrEmpty() && File.Exists(Settings.RainedPath)) {
			Process[] rainedProcesses = Process.GetProcessesByName("Rained");
			string debug = "";
			foreach (Process process in rainedProcesses) {
				debug += $"{process.ProcessName} - {process.Id}\n";
			}
			Logger.Info("Running Rained-Processes:\n" + debug);
			if (rainedProcesses.Length == 0) {
			PopupManager.Add(new ConfirmPopup("Open in Rained?").Okay(() => {
					ProcessStartInfo startInfo = new ProcessStartInfo {
						FileName = Settings.RainedPath,
						UseShellExecute = false,
						CreateNoWindow = false,
						WorkingDirectory = Path.GetDirectoryName(Settings.RainedPath),
						Arguments = $"\"{fileName}\""
					};

					try {
						Process.Start(startInfo);
					}
					catch (Exception ex) {
						Logger.Error($"Error launching Rained: {ex.Message}");
					}
				}
			));}
			else {
				PopupManager.Add(new InfoPopup("Rained is already running!")); // REVIEW - should it even show this popup at all?
			};
		}
	}

	public static void ResizeRoom(int width, int height, bool stretch) {
		Backup();

		Room.width = width;
		Room.height = height;
		Room.geometry = new uint[width * height];

		if (stretch) {
			for (int x = 0; x < width; x++) {
				float xRatio = (width > 1) ? (float)x / (width - 1) : 0;
				int bx = (int)(xRatio * (backupWidth - 1));

				for (int y = 0; y < height; y++) {
					float yRatio = (height > 1) ? (float)y / (height - 1) : 0;
					int by = (int)(yRatio * (backupHeight - 1));

					int i = x * height + y;
					Room.geometry[i] = backupGeometry![bx * backupHeight + by];
				}
			}
		}
		else {
			for (int x = 0; x < width; x++) {
				int bx = x + resizeOffset.x;
				for (int y = 0; y < height; y++) {
					int by = y + resizeOffset.y;
					int i = x * height + y;

					if (bx < 0 || by < 0 || bx >= backupWidth || by >= backupHeight) {
						Room.geometry[i] = 0;
					}
					else {
						Room.geometry[i] = backupGeometry![bx * backupHeight + by];
					}
				}
			}
		}
	}

	private static void ExitDroplet() {
		mode = Mode.World;
		if (Settings.DropletKeepRelativePosition) {
			WorldWindow.cameraOffset = Room.Position + targetCameraPan;
			WorldWindow.cameraPanTo = WorldWindow.cameraOffset;
			WorldWindow.cameraScale = targetCameraScale;
		}
		Room.MoveUpdate();
		DropletWindow.Reset();
	}

	public class DropletMenuItems : MenuItems {
		public DropletMenuItems() {
			this.items = [
				new Dropdown("File", [
					new Button("Save Geometry", b => {
						try {
							SaveGeometry();
							Room.fileModified = true;
							PopupManager.Add(new InfoPopup("Saved successfully"));
						}
						catch (Exception e){
							Logger.Error(e);
							PopupManager.Add(new InfoPopup($"Error:\n{e.Message}"));
						}
					}),

					new Button("Render", b => {
						bool success = true;
						string message = "";
						try {
							if (!Render(out message))
								success = false;
						}
						catch (Exception e) {
							message += e.Message + "\n";
							Logger.Error(e);
							success = false;
						}
						if (success){
							PopupManager.Add(new InfoPopup("Rendered successfully"));
						}
						else
							PopupManager.Add(new InfoPopup($"Render failed!\nMessage: \n{message}View log.txt for more information."));
					}),

					new Button("Export Leditor Project", b => {
						PopupManager.Add(
							new FilesystemPopup(paths => {
								if (paths.Length != 1) return;

								ExportProject(paths[0]);
							}).Filter(FilesystemPopup.SelectionType.Folder).Hint("Data/LevelEditorProjects").ButtonText("Export")
						);
					}),

					new Button("Resize", b => {
						PopupManager.Add(new ResizeLevelPopup());
					}),
				]),


				new Dropdown("View", [
					new ToggleButton("Objects: <Shown|Hidden>", () => showObjects, s => showObjects = s),

					new ToggleButton("Position: <Shown|Hidden>", () => showMousePosition, s => showMousePosition = s, button => {
						return currentTab == EditorTab.Geometry;
					}),
				]),

				new Button("Exit Droplet", b =>{
					if (dropletHistory.HasUndos && dropletHistory.Last != lastSavedChange)
						PopupManager.Add(new ConfirmPopup("Exit Droplet?\nUnsaved changes will be lost").Okay(ExitDroplet));
					else
						ExitDroplet();
				}),

				new Button("Help", button => {
					PopupManager.Add(new MarkdownPopup("docs/FloodForge-docs/docs/droplet.md"));
				}),
			];
		}
	}
}