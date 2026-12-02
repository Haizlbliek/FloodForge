using System.Diagnostics;
using FloodForge.History;
using FloodForge.Popups;
using FloodForge.World;
using Stride.Core.Extensions;

namespace FloodForge.Droplet;

public static partial class DropletWindow {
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
	public static Room LoadedRoom { get; private set; } = null!;

	private class EditorTab : ExtEnum<EditorTab> {
		public static readonly EditorTab Details = Register("Environment");
		public static readonly EditorTab Geometry = Register("Geometry");
		public static readonly EditorTab Camera = Register("Camera");

		public EditorTab(string id, bool register = false) : base(id, register) {
		}
	}
	public const float sideBarWidth = 0.41f;
	public const float topBarHeight = 0.12f;

	private static Vector2 transformedMouse;
	private static Rect roomRect;
	private static Vector2i mouseTile;
	private static Vector2i lastMouseTile;
	private static bool blockMouse;

	private static EditorTab currentTab = EditorTab.Details;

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
			targetCameraScale = Mathf.Clamp(targetCameraScale, 2.5f, 1f * MathF.Max(LoadedRoom.width, LoadedRoom.height));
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

		targetCameraPan.x = Mathf.Clamp(targetCameraPan.x, -(Main.screenBounds.x - sideBarWidth) * cameraScale, Main.screenBounds.x * cameraScale + LoadedRoom.width);
		targetCameraPan.y = Mathf.Clamp(targetCameraPan.y, -(Main.screenBounds.y - topBarHeight) * cameraScale - LoadedRoom.height, Main.screenBounds.y * cameraScale);

		cameraOffset += (targetCameraPan - cameraOffset) * (1f - MathF.Pow(1f - Settings.CameraPanSpeed, Program.Delta * 60f));
	}

	private static void DrawTileBlock(int startX, int startY, int endX, int endY, Func<int, int, uint> getTile, float alpha) {
		Immediate.Begin(Immediate.PrimitiveType.QUADS);
		for (int x = startX; x < endX; x++) {
			for (int y = startY; y < endY; y++) {
				float x0 = roomRect.x0 + x;
				float y0 = roomRect.y1 - y;
				float x1 = x0 + 1;
				float y1 = y0 - 1;
				uint geo = getTile(x, y);
				if (geo == 0u)
					continue;

				if ((geo % 16) == Room.TILE_SOLID) {
					Immediate.Color(Themes.RoomSolid);
					Immediate.Alpha(alpha);
					Immediate.Vertex(x0, y0); Immediate.Vertex(x1, y0); Immediate.Vertex(x1, y1); Immediate.Vertex(x0, y1);
				}
				else if ((geo % 16) == Room.TILE_PLATFORM) {
					Immediate.Color(Themes.RoomPlatform);
					Immediate.Alpha(alpha);
					Immediate.Vertex(x0, y0); Immediate.Vertex(x1, y0); Immediate.Vertex(x1, y0 - 0.5f); Immediate.Vertex(x0, y0 - 0.5f);
				}
				else if ((geo % 16) == Room.TILE_SLOPE) {
					uint type = (geo & (Room.FLAG_SLOPE_1 | Room.FLAG_SLOPE_2)) / Room.FLAG_SLOPE_1;
					Immediate.Color(Themes.RoomSolid);
					Immediate.Alpha(alpha);

					if (type == 0) { Immediate.Vertex(x0, y1); Immediate.Vertex(x1, y0); Immediate.Vertex(x0, y0); Immediate.Vertex(x0, y1); }
					else if (type == 1) { Immediate.Vertex(x0, y0); Immediate.Vertex(x1, y1); Immediate.Vertex(x0, y1); Immediate.Vertex(x0, y0); }
					else if (type == 2) { Immediate.Vertex(x0, y0); Immediate.Vertex(x1, y0); Immediate.Vertex(x1, y1); Immediate.Vertex(x0, y0); }
					else if (type == 3) { Immediate.Vertex(x0, y1); Immediate.Vertex(x1, y0); Immediate.Vertex(x1, y1); Immediate.Vertex(x0, y1); }
				}
				else if ((geo % 16) == Room.TILE_SHORTCUT_ENTRANCE) {
					Immediate.Color(Themes.RoomShortcutEntrance);
					Immediate.Alpha(alpha);
					Immediate.Vertex(x0, y0); Immediate.Vertex(x1, y0); Immediate.Vertex(x1, y1); Immediate.Vertex(x0, y1);
				}

				if ((geo & Room.FLAG_VERTICAL_POLE) > 0) {
					Immediate.Color(Themes.RoomPole);
					Immediate.Alpha(alpha);
					Immediate.Vertex(x0 + 0.4f, y0); Immediate.Vertex(x1 - 0.4f, y0); Immediate.Vertex(x1 - 0.4f, y1); Immediate.Vertex(x0 + 0.4f, y1);
				}
				if ((geo & Room.FLAG_HORIZONTAL_POLE) > 0) {
					Immediate.Color(Themes.RoomPole);
					Immediate.Alpha(alpha);
					Immediate.Vertex(x0, y0 - 0.4f); Immediate.Vertex(x1, y0 - 0.4f); Immediate.Vertex(x1, y1 + 0.4f); Immediate.Vertex(x0, y1 + 0.4f);
				}
			}
		}
		Immediate.End();

		Program.gl.Enable(EnableCap.Blend);
		Immediate.UseTexture(GeometryTexture);
		Immediate.Begin(Immediate.PrimitiveType.QUADS);
		for (int x = startX; x < endX; x++) {
			for (int y = startY; y < endY; y++) {
				float x0 = roomRect.x0 + x;
				float y0 = roomRect.y1 - y - 1;
				float x1 = x0 + 1;
				float y1 = y0 + 1;
				uint geo = getTile(x, y);

				if ((geo & 15) == Room.TILE_SHORTCUT_ENTRANCE) {
					Immediate.Color(Themes.RoomShortcutRoom);
					Immediate.Alpha(alpha);
					if ((getTile(x, y + 1) & Room.FLAG_SHORTCUT) > 0) UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0f, 0.125f, 0.125f));
					else if ((getTile(x - 1, y) & Room.FLAG_SHORTCUT) > 0) UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0f, 0.25f, 0.125f));
					else if ((getTile(x + 1, y) & Room.FLAG_SHORTCUT) > 0) UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0f, 0.375f, 0.125f));
					else if ((getTile(x, y - 1) & Room.FLAG_SHORTCUT) > 0) UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0f, 0.5f, 0.125f));
					else UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0.125f, 0.25f, 0.25f));
				}
				else if ((geo & Room.FLAG_ROOM_EXIT) > 0) {
					Immediate.Color(Themes.RoomShortcutRoom);
					Immediate.Alpha(alpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0.375f, 0.125f, 0.5f));
				}
				else if ((geo & Room.FLAG_SHORTCUT) > 0) {
					Immediate.Color(Themes.RoomShortcutDot);
					Immediate.Alpha(alpha);
					UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0.125f, 0.125f, 0.25f));
				}

				if ((geo & Room.FLAG_DEN) > 0) { Immediate.Color(Themes.RoomShortcutDen); Immediate.Alpha(alpha); UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0.375f, 0.25f, 0.5f)); }
				if ((geo & Room.FLAG_SCAVENGER_DEN) > 0) { Immediate.Color(Themes.RoomShortcutDen); Immediate.Alpha(alpha); UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0.375f, 0.375f, 0.5f)); }
				if ((geo & Room.FLAG_WACK_A_MOLE_HOLE) > 0) { Immediate.Color(Themes.RoomShortcutDen); Immediate.Alpha(alpha); UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0.375f, 0.5f, 0.5f)); }
				if ((geo & Room.FLAG_GARBAGE_WORM_HOLE) > 0) { Immediate.Color(Themes.RoomShortcutDot); Immediate.Alpha(alpha); UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0.125f, 0.375f, 0.25f)); }
				if ((geo & Room.FLAG_WORMGRASS) > 0) { Immediate.Color(Themes.RoomShortcutDot); Immediate.Alpha(alpha); UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.25f, 0.25f, 0.375f, 0.375f)); }
				if ((geo & Room.FLAG_BATFLY_HIVE) > 0) { Immediate.Color(Themes.RoomShortcutDot); Immediate.Alpha(alpha); UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0.25f, 0.5f, 0.375f)); }
				if ((geo & Room.FLAG_WATERFALL) > 0) { Immediate.Color(Themes.RoomShortcutDot); Immediate.Alpha(alpha); UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.375f, 0.125f, 0.5f, 0.25f)); }
				if ((geo & Room.FLAG_ROCK) > 0) { Immediate.Color(Themes.RoomShortcutDot); Immediate.Alpha(alpha); UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0.125f, 0.25f, 0.25f, 0.375f)); }
				if ((geo & Room.FLAG_SPEAR) > 0) { Immediate.Color(Themes.RoomShortcutDot); Immediate.Alpha(alpha); UI.FillRectNoCall(new UVRect(x0, y0, x1, y1).UV(0f, 0.25f, 0.125f, 0.375f)); }
			}
		}
		Immediate.End();
		Immediate.UseTexture(null);
		Immediate.Alpha(1f);
	}

	private static void DrawWater(bool border) {
		if (border) {
			Rect water = new Rect(roomRect.x0, roomRect.y0, roomRect.x1, roomRect.y0 + LoadedRoom.data.waterHeight + 0.5f);
			Immediate.Color(0f, 0f, 0.5f, 1f);
			UI.Line(water.x0, water.y1, water.x1, water.y1);
			return;
		}

		Program.gl.Enable(EnableCap.Blend);
		Immediate.Color(0f, 0f, 0.5f, 0.5f);
		foreach (RoomVisuals.WaterSpot spot in LoadedRoom.visuals.water) {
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

		roomRect = Rect.FromSize(0f, 0f, LoadedRoom.width, -LoadedRoom.height);
		Immediate.Color(Themes.RoomAir);
		UI.FillRect(roomRect);

		Immediate.Color(Color.Lerp(Themes.RoomAir, Themes.RoomSolid, 0.25f));

		if (Settings.DropletGridVisibility.value == Settings.STDropletGridVisibility.Air) {
			DrawGrid();
		}

		Immediate.Begin(Immediate.PrimitiveType.QUADS);
		for (int x = 0; x < LoadedRoom.width; x++) {
			for (int y = 0; y < LoadedRoom.height; y++) {
				float x0 = roomRect.x0 + x;
				float y0 = roomRect.y1 - y;
				float x1 = x0 + 1;
				float y1 = y0 - 1;

				if ((LoadedRoom.GetTile(x, y) & Room.FLAG_BACKGROUND_SOLID) > 0) {
					Immediate.Vertex(x0, y0);
					Immediate.Vertex(x1, y0);
					Immediate.Vertex(x1, y1);
					Immediate.Vertex(x0, y1);
				}
			}
		}
		Immediate.End();

		if (!LoadedRoom.data.waterInFront && LoadedRoom.data.waterHeight != -1) {
			DrawWater(false);
		}

		Profiler.MarkPoint("preGeo");

		DrawTileBlock(0, 0, LoadedRoom.width, LoadedRoom.height, (x, y) => LoadedRoom.GetTile(x, y), 1f);

		Profiler.MarkPoint("Tiles");

		if (LoadedRoom.data.waterHeight != -1) {
			if (LoadedRoom.data.waterInFront) {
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
		else {
			UpdateNOTGeometryTab();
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
			DrawGeometrySidebar(sidebar);
		}
		else if (currentTab == EditorTab.Details) {
			DrawDetailsSidebar(sidebar);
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
		backupGeometry = [..LoadedRoom.geometry];
		backupWaterHeight = LoadedRoom.data.waterHeight;
		backupWaterInFront = LoadedRoom.data.waterInFront;
		backupEnclosedRoom = LoadedRoom.data.enclosedRoom;
		backupWidth = LoadedRoom.width;
		backupHeight = LoadedRoom.height;
		backupCameras = [.. LoadedRoom.data.cameras.Select(x => x.Clone())];
		backupObjects = [.. LoadedRoom.data.objects.Select(x => x.Clone())];
	}

	public static void Reset() {
		dropletHistory.Clear();
		if (backupGeometry == null) return;

		LoadedRoom.width = backupWidth;
		LoadedRoom.height = backupHeight;
		LoadedRoom.data.waterHeight = backupWaterHeight;
		LoadedRoom.data.waterInFront = backupWaterInFront;
		LoadedRoom.data.enclosedRoom = backupEnclosedRoom;
		LoadedRoom.data.cameras = [.. backupCameras.Select(x => x.Clone())];
		LoadedRoom.data.objects = [.. backupObjects.Select(x => x.Clone())];
		LoadedRoom.valid = true;
		LoadedRoom.geometry = [..backupGeometry];
		backupGeometry = null;
		LoadedRoom.RegenerateGeometry();
		LoadedRoom.visuals.terrainNeedsRefresh = true;
		LoadedRoom.visuals.waterNeedsRefresh = true;
		LoadedRoom.visuals.Refresh();
	}

	public static void LoadRoom(Room room, Vector2 relativeCamPosition) {
		dropletHistory.Clear();
		LoadedRoom = room;

		Backup();
		LoadedRoom.visuals.terrainNeedsRefresh = true;
		LoadedRoom.visuals.waterNeedsRefresh = true;
		if (Main.mode == Main.Mode.Droplet) {
			if (Settings.DropletKeepRelativePosition) {
				cameraOffset = targetCameraPan = relativeCamPosition - room.Position;
				targetCameraScale = cameraScale = WorldWindow.cameraScale;
			}
			else {
				cameraOffset = targetCameraPan = new Vector2(LoadedRoom.width * 0.5f, -LoadedRoom.height * 0.5f);
				targetCameraScale = cameraScale = 40f;
			}
		}
	}

	private static void SaveGeometry() {
		Backup();
		LoadedRoom.visuals.terrainNeedsRefresh = true;
		LoadedRoom.visuals.waterNeedsRefresh = true;
		LoadedRoom.visuals.Refresh();
		lastSavedChange = dropletHistory.Last;
	}

	public static void ResizeRoom(int width, int height, bool stretch) {
		Backup();

		LoadedRoom.width = width;
		LoadedRoom.height = height;
		LoadedRoom.geometry = new uint[width * height];

		for (int x = 0; x < width; x++) {
			int bx = stretch ? (width > 1 ? (int)((float)x / (width - 1) * (backupWidth - 1)) : 0) : x + resizeOffset.x;

			for (int y = 0; y < height; y++) {
				int by = stretch ? (height > 1 ? (int)((float)y / (height - 1) * (backupHeight - 1)) : 0) : y + resizeOffset.y;
				int i = x * height + y;

				LoadedRoom.geometry[i] = (bx < 0 || by < 0 || bx >= backupWidth || by >= backupHeight) ? 0 : backupGeometry![bx * backupHeight + by];
			}
		}
	}

	private static void ExitDroplet() {
		Main.mode = Main.Mode.World;
		if (Settings.DropletKeepRelativePosition) {
			WorldWindow.cameraOffset = LoadedRoom.Position + targetCameraPan;
			WorldWindow.cameraPanTo = WorldWindow.cameraOffset;
			WorldWindow.cameraScale = targetCameraScale;
		}
		LoadedRoom.MoveUpdate();
		DropletWindow.Reset();
	}

	private static void TryOpenInRained(string filePath) {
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
							Arguments = $"\"{filePath}\""
						};

						try {
							Process.Start(startInfo);
						}
						catch (Exception ex) {
							Logger.Error($"Error launching Rained: {ex.Message}");
						}
					}
				));
			}
			else {
				PopupManager.Add(new InfoPopup("Rained is already running!")); // REVIEW - should it even show this popup at all?
			};
		}
	}

	public class DropletMenuItems : MenuItems {
		public DropletMenuItems() {
			this.items = [
				new Dropdown("File", [
					new Button("Save Geometry", b => {
						try {
							SaveGeometry();
							LoadedRoom.fileModified = true;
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
							SaveGeometry();
							if (!RoomUtils.Render(LoadedRoom, out message))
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

								string filePath = Path.Combine(paths[0], LoadedRoom.name + ".txt");
								RoomUtils.ExportProject(LoadedRoom, filePath);

								TryOpenInRained(filePath);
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