using FloodForge.Popups;
using FloodForge.Rendering;
using Stride.Core.Extensions;

namespace FloodForge.World;

public class Room : MapDraggable {
	public const uint FLAG_VERTICAL_POLE = 16;
	public const uint FLAG_HORIZONTAL_POLE = 32;
	public const uint FLAG_ROOM_EXIT = 64;
	public const uint FLAG_SHORTCUT = 128;
	public const uint FLAG_DEN = 256;
	public const uint FLAG_BACKGROUND_SOLID = 512;
	// 1024 and 2048 are for slopes
	public const uint FLAG_SCAVENGER_DEN = 4096;
	public const uint FLAG_WACK_A_MOLE_HOLE = 8192;
	public const uint FLAG_GARBAGE_WORM_HOLE = 16384;
	public const uint FLAG_WORMGRASS = 32768;
	public const uint FLAG_BATFLY_HIVE = 65536;
	public const uint FLAG_WATERFALL = 131072;
	public const uint FLAG_ROCK = 262144;
	public const uint FLAG_SPEAR = 524288;

	public bool fileModified = false;
	public string? oldName;
	public string OldName { get { return this.oldName ?? this.name; } }
	public bool retainOldFiles;
	public List<(string imageID, byte[] image)> renderedImages = [];
	public bool pathOutsideRoomsFolder = false;
	public string path;
	public string name;

	public bool isVirtualRoom = false;
	public List<ReplaceRoom> replaceRooms = [];
	public List<ReplaceRoom> referencingReplaceRooms = [];

	public Conditional conditional;
	public int width;
	public int height;
	public bool valid;
	public readonly RoomData data;
	public readonly RoomVisuals visuals;
	public uint[] geometry = null!;
	public List<(RoomExitType, Vector2i)> allRoomExitPoints = [];
	public List<Vector2i> allShortcutEntrancePoints = [];
	public List<Vector2i> roomExits = [];
	public Dictionary<Vector2i, RoomConnection> roomExitPaths = [];
	public Dictionary<Vector2i, (RoomConnection, bool matchesWithRoomExitPath)> shortcutEntrancePaths = [];
	public List<Den> dens = [];
	public List<GarbageWormDen> garbageWormDens = [];

	public List<Connection> connections = [];

	public int roomExitCount = 0;
	public List<Vector2i> denShortcutEntrances = [];
	public List<Vector2i> scavengerHoles = [];
	public List<Vector2i> roomBorderExits = []; // includes side, sky & sea exits
	public List<Vector2i> batflyHives = [];
	public int GarbageWormHoleIndex => this.roomExitCount + this.denShortcutEntrances.Count + this.scavengerHoles.Count + this.roomBorderExits.Count + this.batflyHives.Count;
	public bool hasGarbageWormHoles = false;

	protected override bool IsVisible() {
		return this.conditional.CheckWorldTimelineVisibility() && WorldWindow.VisibleLayers[this.data.layer];
	}

	protected override bool IsSelectable() {
		return base.IsSelectable();
	}

	protected override bool IsDraggable() {
		return base.IsDraggable() && this.data.lockState != RoomLockState.locked;
	}

	public bool LockedByConnections() {
		foreach (Connection connection in this.connections) {
			if (connection.roomA.data.lockState == RoomLockState.locked || connection.roomB.data.lockState == RoomLockState.locked)
				return true;
		}
		return false;
	}

	public Room(string path, string name, bool pathOutsideRoomsFolder = false) {
		this.pathOutsideRoomsFolder = pathOutsideRoomsFolder;
		this.path = path;
		this.name = WorldWindow.region.worldFileLowerCase != null ? ((bool)WorldWindow.region.worldFileLowerCase ? name.ToLowerInvariant() : name.ToUpperInvariant()) : name;

		this.CanonPosition = Vector2.Zero;
		this.DevPosition = Vector2.Zero;
		this.width = 1;
		this.height = 1;
		this.valid = false;

		this.data = new RoomData();
		this.visuals = new RoomVisuals(this);

		this.conditional = new();

		try {
			this.LoadGeometryFromFile();
			this.LoadSettings();
			this.visuals.Refresh();
			this.GenerateMesh();
			this.GenerateWaterMesh();
			this.CheckImages();
		}
		catch (Exception e) {
			Logger.Error($"Failed to load {this.name}!\n{e}");
			try {
				this.SetToInvalidRoom();
				PopupManager.Add(new InfoPopup($"Failed to load {this.name}!"));
			}
			catch { }
		}
	}

	public Room(string roomName, int width, int height, bool fillLayer1, bool fillLayer2, bool createCameras) {
		this.path = "";
		this.name = roomName;
		this.conditional = new();

		this.width = width;
		this.height = height;

		this.geometry = new uint[width * height];
		for (int i = 0; i < this.geometry.Length; i++) {
			this.geometry[i] = fillLayer1 ? 1 : (fillLayer2 ? FLAG_BACKGROUND_SOLID : 0);
		}

		this.data = new();

		if (createCameras) { // REVIEW - offset cameras so their median is aligned to the middle of the room
			int screenWidth = (int) Math.Round((width + 4.0) / 52.0);
			int screenHeight = (int) Math.Round((height + 5.0) / 40.0);

			for (int y = 0; y < screenHeight; y++) {
				for (int x = 0; x < screenWidth; x++) {
					this.data.cameras.Add(new RoomData.Camera() { position = new(-212 + x * 1024, -34 + 768 * y) });
				}
			}

			if (screenHeight <= 0 && screenWidth <= 0)
				this.data.cameras.Add(new RoomData.Camera() { position = new(-212, -34) });
		}
		else
			this.data.cameras.Add(new RoomData.Camera() { position = new(-220, -50) });

		this.visuals = new(this) {
			terrainNeedsRefresh = true,
			waterNeedsRefresh = true
		};
		this.visuals.Refresh();
		this.valid = true;
		this.EnsureConnections();
		this.GenerateMesh();
		this.GenerateWaterMesh();
		this.CheckImages();
	}

	public void CopyTo(Room target) {
		target.data.attractiveness = this.data.attractiveness;
		target.data.blockedBatMigration = this.data.blockedBatMigration;
		List<RoomData.Camera> cameras = [];
		foreach (RoomData.Camera camera in this.data.cameras)
			cameras.Add(new() { angles = [..camera.angles], position = camera.position });
		target.data.cameras = cameras;
		target.data.enclosedRoom = this.data.enclosedRoom;
		target.data.hidden = this.data.hidden;
		target.data.layer = this.data.layer;
		target.data.merge = this.data.merge;
		List<DevObject> objects = [];
		foreach (DevObject devObject in this.data.objects)
			objects.Add(devObject.Clone());
		target.data.objects = objects;
		target.data.subregion = this.data.subregion;
		target.data.tags = [.. this.data.tags];
		target.data.warpable = this.data.warpable;
		target.data.waterHeight = this.data.waterHeight;
		target.data.waterInFront = this.data.waterInFront;

		target.visuals.hasTerrain = this.visuals.hasTerrain;
		target.visuals.terrain = this.visuals.terrain;
		target.visuals.water = this.visuals.water;
		target.visuals.Refresh();

		target.geometry = [.. this.geometry];
		target.fileModified = true;

		target.allRoomExitPoints = [.. this.allRoomExitPoints];
		target.allShortcutEntrancePoints = [.. this.allShortcutEntrancePoints];
		target.denShortcutEntrances = [.. this.denShortcutEntrances];
		target.garbageWormDens = [.. this.garbageWormDens];
		target.shortcutEntrancePaths = this.shortcutEntrancePaths.Clone();

		target.GenerateMesh();
		target.GenerateWaterMesh();
		target.CheckImages();
		target.EnsureConnections();
	}

	public void SetToInvalidRoom() {
		this.valid = false;
		this.width = 72;
		this.height = 43;
		this.geometry = new uint[this.width * this.height];
	}

	public bool HasDen(int id) {
		return this.HasDen01(id - this.roomExitCount) || id == this.GarbageWormHoleIndex;
	}

	public bool HasDen01(int id) {
		return id >= 0 && id < this.dens.Count;
	}

	public Den GetDen(int id) {
		return this.GetDen01(id - this.roomExitCount);
	}

	public int GetDenId(Vector2i pos) {
		return this.denShortcutEntrances.IndexOf(pos) + this.roomExitCount;
	}

	public int GetDenId01(Vector2i pos) {
		return this.denShortcutEntrances.IndexOf(pos);
	}

	public int GetDenId(Den den) {
		if (!this.dens.Contains(den))
			throw new Exception($"Den not present in room {this.name}!");
		return this.dens.IndexOf(den) + this.roomExitCount;
	}

	public Den GetDen01(int id) {
		if (id < 0 || id >= this.dens.Count) {
			throw new Exception($"Invalid Den {id} for {this.name}");
		}

		return this.dens[id];
	}

	public bool ValidConnection(uint index) {
		return index < this.roomExits.Count;
	}

	public void Connect(Connection connection) {
		this.connections.Add(connection);
	}

	public void Disconnect(Connection connection) {
		this.connections.Remove(connection);
	}

	public override void MoveUpdate() {
		foreach (Connection connection in this.connections) {
			connection.recalculateBezier = true;
		}
	}

	private static void SetCameraAngle(string from, ref Vector2 angle) {
		try {
			int commaIndex = from.IndexOf(',');
			if (commaIndex == -1)
				throw new FormatException();

			double theta = double.Parse(from[..commaIndex]) * (Math.PI / 180.0);
			double radius = double.Parse(from[(commaIndex + 1)..]);

			angle.x = (float) (Math.Sin(theta) * radius);
			angle.y = (float) (Math.Cos(theta) * radius);
		}
		catch (Exception) {
			Logger.Warn("Failed parsing camera angle: " + from);
		}
	}

	protected virtual void LoadGeometryFromFile() {
		if (!File.Exists(this.path)) {
			Logger.Warn($"Failed to load '{this.name}'. File '{this.path}' doesn't exist");
			this.SetToInvalidRoom();
			return;
		}

		string[] lines = File.ReadAllLines(this.path);

		string[] levelData = lines[1].Split('|');
		if (levelData.Length <= 0) {
			Logger.Warn($"Failed to load '{this.name}'. File contains no leveldata.");
			this.SetToInvalidRoom();
			return;
		}
		this.width = int.Parse(levelData[0][..levelData[0].IndexOf('*')]);
		this.height = int.Parse(levelData[0][(levelData[0].IndexOf('*') + 1)..]);
		this.geometry = new uint[this.width * this.height];
		if (levelData.Length == 1) {
			this.data.waterHeight = -1;
			this.data.waterInFront = false;
		}
		else {
			this.data.waterHeight = int.Parse(levelData[1]);
			this.data.waterInFront = int.Parse(levelData[2]) == 1;
		}

		string[] camerasData = lines[3].Split('|', StringSplitOptions.RemoveEmptyEntries);
		foreach (string cameraData in camerasData) {
			string[] parts = cameraData.Split(',');
			if (parts.Length < 2) {
				Logger.Warn($"Room has invalid camera position count ({cameraData})");
				continue;
			}

			int x = 0, y = 0;
			try {
				x = int.Parse(parts[0]);
				y = int.Parse(parts[1]);
			}
			catch {
				Logger.Warn($"Room has invalid camera position ({cameraData})");
			}
			this.data.cameras.Add(new RoomData.Camera() {
				position = new Vector2(x, y)
			});
		}

		this.data.enclosedRoom = lines[4].Contains("Solid");

		if (lines.Length >= 13 && lines[12].StartsWith("camera angles:")) {
			string[] angleData = lines[12][(lines[12].IndexOf(':') + 1)..].Split('|');
			for (int i = 0; i < this.data.cameras.Count; i++) {
				if (i >= angleData.Length)
					break;

				string[] angles = angleData[i].Split(';');
				if (angles.Length != 4) {
					Logger.Warn($"Failed to parse camera {i}; Not enough camera angles");
					continue;
				}

				SetCameraAngle(angles[0], ref this.data.cameras[i].angles[0]);
				SetCameraAngle(angles[1], ref this.data.cameras[i].angles[1]);
				SetCameraAngle(angles[2], ref this.data.cameras[i].angles[2]);
				SetCameraAngle(angles[3], ref this.data.cameras[i].angles[3]);
			}
		}

		string[] objectData = lines[5].Split('|', StringSplitOptions.RemoveEmptyEntries);

		string[] geometryData = lines[11].Split('|', StringSplitOptions.RemoveEmptyEntries);
		int idx = 0;
		foreach (string tile in geometryData) {
			byte[] data = [.. tile.Split(',').Select(byte.Parse)];
			this.geometry[idx] = data[0];
			if (data[0] == 4)
				this.geometry[idx] |= FLAG_SHORTCUT;

			for (int i = 1; i < data.Length; i++) {
				switch (data[i]) {
					case 1:
						this.geometry[idx] |= FLAG_VERTICAL_POLE;
						break;
					case 2:
						this.geometry[idx] |= FLAG_HORIZONTAL_POLE;
						break;
					case 3:
						this.geometry[idx] |= FLAG_SHORTCUT;
						break;
					case 6:
						this.geometry[idx] |= FLAG_BACKGROUND_SOLID;
						break;
					case 7:
						this.geometry[idx] |= FLAG_BATFLY_HIVE;
						break;
					case 8:
						this.geometry[idx] |= FLAG_WATERFALL;
						break;
					case 9:
						this.geometry[idx] |= FLAG_WACK_A_MOLE_HOLE;
						break;
					case 10:
						this.geometry[idx] |= FLAG_GARBAGE_WORM_HOLE;
						break;
					case 11:
						this.geometry[idx] |= FLAG_WORMGRASS;
						break;

					case 4:
						this.geometry[idx] = this.geometry[idx] | FLAG_ROOM_EXIT | FLAG_SHORTCUT;
						this.allRoomExitPoints.Add((RoomExitType.Room, new Vector2i(idx / this.height, idx % this.height)));
						break;

					case 5:
						this.geometry[idx] = this.geometry[idx] | FLAG_DEN | FLAG_SHORTCUT;
						this.allRoomExitPoints.Add((RoomExitType.Den, new Vector2i(idx / this.height, idx % this.height)));
						break;

					case 12:
						this.geometry[idx] = this.geometry[idx] | FLAG_SCAVENGER_DEN | FLAG_SHORTCUT;
						this.allRoomExitPoints.Add((RoomExitType.Scavenger, new Vector2i(idx / this.height, idx % this.height)));
						break;
				}
			}
			idx++;
		}

		this.valid = true;
		this.CheckShortcutEntrancePoints();

		idx = 0;
		for (int x = 0; x < this.width; x++) {
			for (int y = 0; y < this.height; y++) {
				if ((this.geometry[idx] & 15) == 2) {
					int bits = 0;
					bits += (this.GetTile(x - 1, y) % 16 == 1u) ? 1 : 0;
					bits += (this.GetTile(x + 1, y) % 16 == 1u) ? 2 : 0;
					bits += (this.GetTile(x, y - 1) % 16 == 1u) ? 4 : 0;
					bits += (this.GetTile(x, y + 1) % 16 == 1u) ? 8 : 0;
					int type = -1;

					if (bits == 1 + 4)
						type = 0;
					else if (bits == 1 + 8)
						type = 1;
					else if (bits == 2 + 4)
						type = 2;
					else if (bits == 2 + 8)
						type = 3;

					if (type == -1) {
						if (Settings.DEBUGLogInvalidSlopes) {
							Logger.Note($"Invalid slope type {this.name}({x}, {y})");
						}
					}
					else {
						this.geometry[idx] += (uint) (1024 * type);
					}
				}

				idx++;
			}
		}

		foreach (string obj in objectData) {
			string[] item = obj.Split(',');
			if (item.Length != 3) {
				Logger.Warn("Failed to parse object: " + obj);
				continue;
			}

			if (!int.TryParse(item[1], out int x)) {
				Logger.Warn("Failed to parse object: " + obj);
			}
			if (!int.TryParse(item[2], out int y)) {
				Logger.Warn("Failed to parse object: " + obj);
			}

			this.geometry[y - 1 + (x - 1) * this.height] += item[0] == "0" ? FLAG_ROCK : FLAG_SPEAR;
		}

		this.EnsureConnections();
	}

	protected virtual void LoadSettings() {
		if (this.path.IsNullOrEmpty())
			return;

		this.data.objects.Clear();

		string folder = Path.GetDirectoryName(this.path)!;
		string? settingsPath = PathUtil.FindFile(folder, this.name + "_settings.txt");
		if (settingsPath == null)
			return;

		foreach (string line in File.ReadLines(settingsPath)) {
			if (line.StartsWith("PlacedObjects: ")) {
				string data = line["PlacedObjects: ".Length..];
				string[] poData = data.Split([", "], StringSplitOptions.RemoveEmptyEntries);

				foreach (string po in poData) {
					try {
						int start = po.IndexOf('<');
						int next = po.IndexOf('>', start);
						int end = po.IndexOf('>', next + 1);

						string xStr = po.Substring(start + 1, next - start - 1);
						string yStr = po.Substring(next + 2, end - next - 2);
						string last = po[(end + 2)..];

						Vector2 pos = new Vector2(float.Parse(xStr), float.Parse(yStr));
						string[] splits = last.Split('~', StringSplitOptions.None);

						int separatorIdx = po.IndexOf('>');
						string key = separatorIdx != -1 ? po[..separatorIdx] : po;

						if (DevObjects.objectFactories.TryGetValue(key, out Func<DevObject>? createObject)) {
							DevObject obj = createObject();
							if (obj is ISaveableObject saveable) {
								saveable.Load(pos, splits);
							}
							this.data.objects.Add(obj);
						}
						else {
							Texture texture = Mods.GetObjectTexture(key);
							if (texture == Mods.Unknown) continue;

							GenericItemObject obj = new GenericItemObject(key, texture);
							obj.nodes[0].position = pos;
							this.data.objects.Add(obj);
						}
					}
					catch {
						Logger.Warn("Failed to parse Placed Object: " + po);
					}
				}
			}
		}
	}

	public struct RoomConnection(RoomPath path, RoomPathEndType startType, RoomPathEndType endType) {
		public RoomPath path = path;
		public RoomPathEndType startType = startType;
		public RoomPathEndType endType = endType;
	}

	public enum RoomPathEndType {
		deadend,
		shortcutEntrance,
		roomExit,
		den,
		wackAMoleHole,
		scavengerDen
	}

	public class RoomPath {
		public Vector2i[] Path;
		public Vector2i StartPosition {
			get {
				return this.Path?.Length > 0 ? this.Path[0] : Vector2i.Zero;
			}
		}
		public Vector2i EndPosition {
			get {
				return this.Path?.Length > 1 ? this.Path[^1] : this.StartPosition;
			}
		}
		public Vector2i StartDirection {
			get {
				return this.Path.Length > 1 ? (this.Path[1] - this.Path[0]) * new Vector2i(-1, 1) : Vector2i.Zero;
			}
		}
		public bool isDeadEnd = false;
		public Vector2i EndDirection => (this.isDeadEnd || this.Path.Length <= 1) ? Vector2i.Zero : (this.Path[^1] - this.Path[^2]);
		public RoomPath(Room room, Vector2i startPosition) {
			Vector2i forwardDirection = Vector2i.Zero;
			Vector2i currentPosition = startPosition;
			bool hasDirection = true;
			if (room.TileIsShortcut(currentPosition.x - 1, currentPosition.y)) {
				forwardDirection.x = -1;
			}
			else if (room.TileIsShortcut(currentPosition.x, currentPosition.y + 1)) {
				forwardDirection.y = 1;
			}
			else if (room.TileIsShortcut(currentPosition.x + 1, currentPosition.y)) {
				forwardDirection.x = 1;
			}
			else if (room.TileIsShortcut(currentPosition.x, currentPosition.y - 1)) {
				forwardDirection.y = -1;
			}

			List<Vector2i> pathTaken = [];
			pathTaken.Add(currentPosition);
			uint pathEndFlag = FLAG_ROOM_EXIT | FLAG_WACK_A_MOLE_HOLE | FLAG_DEN | FLAG_SCAVENGER_DEN;
			for (int runs = 0; runs < 10000; runs++) {
				currentPosition += forwardDirection;
				if (!pathTaken.Contains(currentPosition))
					pathTaken.Add(currentPosition);

				if (!room.TileIsShortcut(currentPosition.x + forwardDirection.x, currentPosition.y + forwardDirection.y)) {
					Vector2i lastDirection = forwardDirection;

					forwardDirection.x = 0;
					forwardDirection.y = 0;
					hasDirection = false;
					if (lastDirection.x != 1 && (room.TileIsShortcut(currentPosition.x - 1, currentPosition.y) || ((room.GetTile(currentPosition.x - 1, currentPosition.y) & pathEndFlag) > 0))) {
						forwardDirection.x = -1;
						hasDirection = true;
					}
					else if (lastDirection.y != -1 && room.TileIsShortcut(currentPosition.x, currentPosition.y + 1) || ((room.GetTile(currentPosition.x, currentPosition.y + 1) & pathEndFlag) > 0)) {
						forwardDirection.y = 1;
						hasDirection = true;
					}
					else if (lastDirection.x != -1 && room.TileIsShortcut(currentPosition.x + 1, currentPosition.y) || ((room.GetTile(currentPosition.x + 1, currentPosition.y) & pathEndFlag) > 0)) {
						forwardDirection.x = 1;
						hasDirection = true;
					}
					else if (lastDirection.y != 1 && room.TileIsShortcut(currentPosition.x, currentPosition.y - 1) || ((room.GetTile(currentPosition.x, currentPosition.y - 1) & pathEndFlag) > 0)) {
						forwardDirection.y = -1;
						hasDirection = true;
					}
				}

				if ((room.GetTile(currentPosition.x, currentPosition.y) & 15) == 4 || (room.GetTile(currentPosition.x, currentPosition.y) & pathEndFlag) > 0) {
					hasDirection = true;
					break;
				}

				if (!hasDirection)
					break;
				if (runs + 1 == 10000)
					hasDirection = false;
			}
			this.Path = [.. pathTaken];
			this.isDeadEnd = !hasDirection;
		}
	}

	void CheckShortcutEntrancePoints() {
		this.allShortcutEntrancePoints.Clear();
		for (int y = 0; y < this.height; y++) {
			for (int x = 0; x < this.width; x++) {
				if ((this.GetTile(x, y) & FLAG_SHORTCUT) > 0) {
					int[] tiles = new int[9];

					int index = 0;
					for (int y2 = y - 1; y2 < y + 2; y2++) {
						for (int x2 = x - 1; x2 < x + 2; x2++) {
							int result = ((this.GetTile(x2, y2) & 15) == 1) ? 1 : 0;                    //  1 == solid
							result += ((this.GetTile(x2, y2) & FLAG_SHORTCUT) > 0) ? 2 : 0;         //  2 == shortcut
							result += ((this.GetTile(x2, y2) & FLAG_ROOM_EXIT) > 0) ? 4 : 0;            //  4 == roomexit
							result += ((this.GetTile(x2, y2) & FLAG_DEN) > 0) ? 8 : 0;              //  8 == den
							result += ((this.GetTile(x2, y2) & FLAG_SCAVENGER_DEN) > 0) ? 16 : 0;       // 16 == scav
							result += ((this.GetTile(x2, y2) & FLAG_WACK_A_MOLE_HOLE) > 0) ? 32 : 0;    // 32 == wack-a-mole-hole
							tiles[index] = result;
							index++;
						}
					}

					int directionCount = 0;
					int airGaps = 0;

					// only check rest if the tile is just a shortcut
					if (tiles[4] == 2 || tiles[4] == 3) {
						// check if all corners are solid
						if ((tiles[0] & 1) == 0 || (tiles[2] & 1) == 0 || (tiles[6] & 1) == 0 || (tiles[8] & 1) == 0)
							airGaps = 99;

						int dirFlags = 0;
						int airFlags = 0;
						if ((tiles[1] & 62) > 0) {
							directionCount++;
							dirFlags |= 1;
						}
						if ((tiles[1] & 1) == 0) {
							airGaps++;
							airFlags |= 8;
						}
						if ((tiles[3] & 62) > 0) {
							directionCount++;
							dirFlags |= 2;
						}
						if ((tiles[3] & 1) == 0) {
							airGaps++;
							airFlags |= 4;
						}
						if ((tiles[5] & 62) > 0) {
							directionCount++;
							dirFlags |= 4;
						}
						if ((tiles[5] & 1) == 0) {
							airGaps++;
							airFlags |= 2;
						}
						if ((tiles[7] & 62) > 0) {
							directionCount++;
							dirFlags |= 8;
						}
						if ((tiles[7] & 1) == 0) {
							airGaps++;
							airFlags |= 1;
						}

						// check:
						// - that only one of the sides is air,
						// - that only one of the sides has direction
						// - that the shortcut's direction and the airgap's direction are correct
						// (correct as in opposite, which is why the bit assignments are opposite)
						if ((directionCount == 1) && (airGaps == 1) && (airFlags == dirFlags)) {
							this.allShortcutEntrancePoints.Add(new Vector2i(x, y));
						}
					}
				}
			}
		}
	}

	protected void EnsureConnections() {
		this.roomExits.Clear();
		this.roomExitPaths.Clear();
		this.shortcutEntrancePaths.Clear();
		this.denShortcutEntrances.Clear();
		
		this.roomExitCount = 0;
		this.scavengerHoles.Clear();
		this.roomBorderExits.Clear();
		this.batflyHives.Clear();
		this.hasGarbageWormHoles = false;

		List<(RoomExitType type, Vector2i position)> newList = [];
		for (int y = 0; y < this.height; y++) {
			for (int x = 0; x < this.width; x++) {
				if ((this.GetTile(x, y) & FLAG_GARBAGE_WORM_HOLE) > 0)
					this.hasGarbageWormHoles = true;
				foreach ((RoomExitType _, Vector2i position) item in this.allRoomExitPoints) {
					if (item.position == new Vector2i(x, y)) {
						newList.Add(item);
					}
				}
			}
		}
		this.allRoomExitPoints = newList[..];

		for (int i = 0; i < this.allRoomExitPoints.Count; i++) {
			if (this.allRoomExitPoints[i].Item1 == RoomExitType.Room)
				this.roomExits.Add(this.allRoomExitPoints[i].Item2);

			RoomPath roomExitPath = new RoomPath(this, this.allRoomExitPoints[i].Item2);

			uint Tile = this.GetTile(roomExitPath.StartPosition);

			RoomPathEndType startType = RoomPathEndType.roomExit;
			if ((Tile & FLAG_DEN) > 0)
				startType = RoomPathEndType.den;
			else if ((Tile & FLAG_SCAVENGER_DEN) > 0)
				startType = RoomPathEndType.scavengerDen;
			else if ((Tile & FLAG_WACK_A_MOLE_HOLE) > 0)
				startType = RoomPathEndType.wackAMoleHole;

			Tile = this.GetTile(roomExitPath.EndPosition);

			RoomPathEndType endType = RoomPathEndType.deadend;
			if (!roomExitPath.isDeadEnd) {
				endType = RoomPathEndType.shortcutEntrance;
				if ((Tile & FLAG_ROOM_EXIT) > 0)
					endType = RoomPathEndType.roomExit;
				else if ((Tile & FLAG_DEN) > 0)
					endType = RoomPathEndType.den;
				else if ((Tile & FLAG_SCAVENGER_DEN) > 0)
					endType = RoomPathEndType.scavengerDen;
				else if ((Tile & FLAG_WACK_A_MOLE_HOLE) > 0)
					endType = RoomPathEndType.wackAMoleHole;
			}

			if (startType == RoomPathEndType.roomExit) {
				this.roomExitPaths.Add(this.allRoomExitPoints[i].Item2, new RoomConnection(roomExitPath, startType, endType));
			}
		}

		for (int i = 0; i < this.allShortcutEntrancePoints.Count; i++) {
			RoomPath shortcutPath = new RoomPath(this, this.allShortcutEntrancePoints[i]);

			RoomPathEndType startType = RoomPathEndType.shortcutEntrance;

			uint Tile = this.GetTile(shortcutPath.EndPosition);
			RoomPathEndType endType = RoomPathEndType.deadend;
			if (!shortcutPath.isDeadEnd) {
				endType = RoomPathEndType.shortcutEntrance;
				if ((Tile & FLAG_ROOM_EXIT) > 0)
					endType = RoomPathEndType.roomExit;
				else if ((Tile & FLAG_DEN) > 0)
					endType = RoomPathEndType.den;
				else if ((Tile & FLAG_SCAVENGER_DEN) > 0)
					endType = RoomPathEndType.scavengerDen;
				else if ((Tile & FLAG_WACK_A_MOLE_HOLE) > 0)
					endType = RoomPathEndType.wackAMoleHole;
			}
			bool hasMatchingRoomExit = false;
			if (this.roomExitPaths.TryGetValue(shortcutPath.EndPosition, out RoomConnection value)) {
				if (value.endType == RoomPathEndType.shortcutEntrance && value.path.EndPosition == shortcutPath.StartPosition) {
					hasMatchingRoomExit = true;
				}
			}
			this.shortcutEntrancePaths.Add(this.allShortcutEntrancePoints[i], (new RoomConnection(shortcutPath, startType, endType), hasMatchingRoomExit));
			if (endType == RoomPathEndType.den) {
				this.denShortcutEntrances.Add(shortcutPath.StartPosition);
			}
			else if (endType == RoomPathEndType.scavengerDen) {
				this.scavengerHoles.Add(shortcutPath.StartPosition);
			}
			else if (endType == RoomPathEndType.roomExit) {
				this.roomExitCount++;
			}
		}

		// Side Exits
		bool wasL = false, wasR = false;
		for (int y = 0; y < this.height; y++) {
			bool airL = (this.GetTile(0, y) & 15) != 1;
			bool airR = (this.GetTile(this.width - 1, y) & 15) != 1;
			if (airL && !wasL)
				this.roomBorderExits.Add(new(0, y));
			if (airR && !wasR)
				this.roomBorderExits.Add(new(this.width - 1, y));
			wasL = airL;
			wasR = airR;
		}

		// Sky & Sea Exits
		wasL = false;
		wasR = false;
		for (int x = 0; x < this.width; x++) {
			bool airL = (this.GetTile(x, 0) & 15) != 1;
			bool airR = (this.GetTile(x, this.height - 1) & 15) != 1;
			if (airL && !wasL)
				this.roomBorderExits.Add(new(x, 0));
			if (airR && !wasR && this.data.waterHeight >= 0)
				this.roomBorderExits.Add(new(x, this.height - 1));
			wasL = airL;
			wasR = airR;
		}

		// Batfly Hives
		for (int y = 0; y < this.height; y++) {
			wasL = false;
			for (int x = 0; x < this.width; x++) {
				bool hive = (this.GetTile(x, y) & FLAG_BATFLY_HIVE) > 0;
				if (!wasL && hive)
					this.batflyHives.Add(new(x, y));
				wasL = hive;
			}
		}

		foreach (Vector2i _ in this.denShortcutEntrances) {
			this.dens.Add(new Den());
		}
	}

	protected void CheckImages() {
		if (!Settings.WarnMissingImages)
			return;

		string path = PathUtil.Parent(this.path);
		for (int i = 0; i < this.data.cameras.Count; i++) {
			string imageFile = $"{this.name}_{i + 1}.png";

			if (PathUtil.FindFile(path, imageFile) == null) {
				Logger.Warn($"{this.name} is missing image {imageFile}");
			}
		}
	}

	public void RegenerateGeometry() {
		this.allRoomExitPoints.Clear();
		this.allShortcutEntrancePoints.Clear();

		int idx = 0;
		for (int x = 0; x < this.width; x++) {
			for (int y = 0; y < this.height; y++) {
				if ((this.geometry[idx] & FLAG_ROOM_EXIT) > 0) {
					this.allRoomExitPoints.Add((RoomExitType.Room, new Vector2i(x, y)));
				}
				if ((this.geometry[idx] & FLAG_DEN) > 0) {
					this.allRoomExitPoints.Add((RoomExitType.Den, new Vector2i(x, y)));
				}
				if ((this.geometry[idx] & FLAG_SCAVENGER_DEN) > 0) {
					this.allRoomExitPoints.Add((RoomExitType.Scavenger, new Vector2i(x, y)));
				}
				idx++;
			}
		}

		this.CheckShortcutEntrancePoints();
		this.EnsureConnections();

		// LATER: Parse dens
		while (this.dens.Count < this.denShortcutEntrances.Count) {
			this.dens.Add(new Den());
		}
		while (this.dens.Count > this.denShortcutEntrances.Count) {
			this.dens.RemoveAt(0);
		}

		this.GenerateMesh();
		this.GenerateWaterMesh();

		this.RevalidateConnections();
	}

	public void RevalidateConnections() {
		foreach (Connection connection in this.connections) {
			connection.invalid = false;
		}
	}

	public void RegenerateWater() {
		this.GenerateWaterMesh();
	}

	public uint GetTile(Vector2i pos, bool repeatOutside = false) {
		return this.GetTile(pos.x, pos.y, repeatOutside);
	}

	public uint GetTile(int x, int y, bool repeatOutside = false) {
		if (!this.valid)
			return 1u;
		if (x < 0 || y < 0 || x >= this.width || y >= this.height) {
			if (!repeatOutside)
				return 1u;
			else {
				return this.GetTile(Math.Clamp(x, 0, this.width - 1), Math.Clamp(y, 0, this.height - 1), false);
			}
		}

		return this.geometry[x * this.height + y];
	}

	public bool TileIsShortcut(int x, int y) {
		uint tile = this.GetTile(x, y);

		return (tile & (FLAG_SHORTCUT | FLAG_ROOM_EXIT | FLAG_SCAVENGER_DEN)) > 0;
	}

	public bool AnyConnectionConnectedTo(uint i) {
		if (this.roomExits.Count <= i)
			return false;

		foreach (Connection connection in this.connections) {
			if (connection.roomA == this && connection.roomAExitID == i)
				return true;
			if (connection.roomB == this && connection.roomBExitID == i)
				return true;
		}

		return false;
	}

	#region Connection information methods
	public Vector2 GetConnectionConnectPoint(uint i, Vector2? position = null) {
		if (!WorldWindow.changeConnectBehaviour) {
			RoomConnection connection = this.roomExitPaths[this.roomExits[(int) i]];
			if (connection.endType == RoomPathEndType.shortcutEntrance) {
				return this.RoomPositionToWorldPosition(this.roomExitPaths[this.roomExits[(int) i]].path.EndPosition, position);
			}
		}
		return this.RoomPositionToWorldPosition(this.roomExits[(int) i], position);
	}

	public Vector2i GetConnectionConnectDirection(uint i) {
		if (!WorldWindow.changeConnectBehaviour) {
			RoomConnection connection = this.roomExitPaths[this.roomExits[(int) i]];
			if (connection.endType == RoomPathEndType.shortcutEntrance) {
				return this.roomExitPaths[this.roomExits[(int) i]].path.EndDirection * new Vector2i(-1, 1);
			}
		}
		return this.roomExitPaths[this.roomExits[(int) i]].path.StartDirection;
	}

	public Vector2 GetShortcutEntranceWorldPoint(uint i, Vector2? position = null) {
		return this.RoomPositionToWorldPosition(this.roomExitPaths[this.roomExits[(int) i]].path.EndPosition, position);
	}
	public Vector2i GetShortcutEntranceRoomPoint(uint i) {
		return this.roomExitPaths[this.roomExits[(int) i]].path.EndPosition;
	}

	public Vector2i GetShortcutEntranceDirection(uint i) {
		return this.roomExitPaths[this.roomExits[(int) i]].path.EndDirection;
	}

	public uint GetRoomExitIDFromShortcut(uint i) {
		return (uint) this.roomExits.IndexOf(this.shortcutEntrancePaths[this.allShortcutEntrancePoints[(int) i]].Item1.path.EndPosition);
	}

	public uint GetShortcutEntranceDirectionInt(uint i) {
		if (i >= this.allShortcutEntrancePoints.Count) {
			throw new Exception($"Invalid shortcut index {i} for {this.name}");
		}
		Vector2i connection = this.GetShortcutEntranceDirection(i);

		if (connection.x <= 0 && connection.y == 0)
			return Direction.Right;
		if (connection.x >= 0 && connection.y == 0)
			return Direction.Left;
		if (connection.y >= 0)
			return Direction.Up;
		if (connection.y <= 0)
			return Direction.Down;

		return Direction.Unknown;
	}

	public Vector2 RoomPositionToWorldPosition(Vector2i roomPosition, Vector2? position = null) {
		return roomPosition * new Vector2i(1, -1) + new Vector2(0.5f, -0.5f) + (position ?? this.Position);
	}
	#endregion

	public bool Inside(Vector2 pos) {
		Vector2 position = this.Position;
		return pos.x >= position.x && pos.y >= position.y - this.height && pos.x < position.x + this.width && pos.y <= position.y;
	}

	public bool Inside(int x, int y) {
		return x >= 0 && x < this.width && y >= 0 && y < this.height;
	}

	public bool Inside(Vector2i pos) {
		return pos.x >= 0 && pos.x < this.width && pos.y >= 0 && pos.y < this.height;
	}

	public bool Intersects(Vector2 from, Vector2 to) {
		Vector2 position = this.Position;
		Vector2 cornerMin = Vector2.Min(from, to);
		Vector2 cornerMax = Vector2.Max(from, to);

		return cornerMax.x >= position.x && cornerMax.y >= position.y - this.height && cornerMin.x < position.x + this.width && cornerMin.y <= position.y;
	}

	#region Rendering
	protected Mesh waterMesh = new Mesh();
	protected MeshRenderable? waterRenderable;
	protected Mesh roomMesh = new Mesh();
	protected MeshRenderable? roomRenderable;
	readonly List<Vector2i> allShortcutEntrances = [];

	public static void FullDraw(MeshRenderable renderable, Vector2 cameraPosition, Vector2 cameraScale, Vector2 translation, Color color, float tintStrength) {
		renderable.PreDraw();
		renderable.UniformMatrix4("projection", false, [.. Matrix4X4.CreateOrthographicOffCenter(-cameraScale.x + cameraPosition.x, cameraScale.x + cameraPosition.x, -cameraScale.y + cameraPosition.y, cameraScale.y + cameraPosition.y, 0f, 1f)]);
		renderable.UniformMatrix4("model", false, [.. Matrix4X4.CreateTranslation(translation.x, translation.y, 0f)]);
		renderable.Uniform4("tintColor", color.r, color.g, color.b, color.a);
		renderable.Uniform1("tintStrength", tintStrength);
		renderable.DoDraw();
	}

	protected static uint TwelveBitLimit = 4095;
	protected static uint HeightMask = 65520;
	protected static uint WidthMask = 268369920;

	protected unsafe virtual void GenerateWaterMesh() {
		if (this.data.waterHeight < 0)
			return;
		this.waterMesh.Clear();

		int waterStartPoint = this.height - this.data.waterHeight - 1;
		int marginedWaterHeight = this.data.waterHeight + 1; // if you want a funny striped water mesh, remove this +1, it's kind of? cool

		List<byte> waterMeshTiles = [];
		// 0000 = nothing
		// 0001 = solid
		// x100 = slope 0 - top, left - NOTE! for generating meshes, keep in mind that this describes the solid slope, not the air slope, which is the part that is meshed.
		// x101 = slope 1 - bottom, left
		// x110 = slope 2 - top, right
		// x111 = slope 3 - bottom, right
		Dictionary<Vector2i, uint> greedyTiles = [];
		// greedyTile
		// contains: startX, startY, width, height, type
		// Dictionary<Vector2i, uint> greedyTiles
		// Vector2i = startX and startY
		// uint = ____xxxxxxxxxxxxyyyyyyyyyyyyzzzz
		// x = width = (uint & 268369920) >> 16
		// y = height = (uint & 65520) >> 4
		// z = type = uint & 15

		for (int x = 0; x < this.width; x++) {
			for (int y = waterStartPoint; y < this.height; y++) {
				uint tile = this.GetTile(x, y);
				uint type = tile & 15;

				if (type == 1)
					waterMeshTiles.Add(1); // add x0001 ==> type = solid
				else if (type == 2) {
					uint direction = (tile >> 10) & 3;
					if (direction == 0)
						waterMeshTiles.Add(4); // add x0100 ==> type = slope 0
					else if (direction == 1)
						waterMeshTiles.Add(5); // add x0101 ==> type = slope 1
					else if (direction == 2)
						waterMeshTiles.Add(6); // add x0110 ==> type = slope 2
					else if (direction == 3)
						waterMeshTiles.Add(7); // add x0111 ==> type = slope 3
				}
				else
					waterMeshTiles.Add(0);
			}
		}

		// REVIEW - supply tile array to unified GreedyMesher algorithm for less duplicated code
		// merging tiles horizontally
		for (int y = waterStartPoint; y < this.height; y++) {
			for (int x = 0; x < this.width;) {
				// first: get tiletype
				Vector2i key = new Vector2i(x, y);
				int indexer = x * marginedWaterHeight + (y - waterStartPoint);
				byte tileType = waterMeshTiles[indexer];
				// then: look rightwards
				uint stripWidth = 1;
				x++;
				indexer += marginedWaterHeight;
				for (;x <= this.width; x++, indexer += marginedWaterHeight) {
					// until a nonmatching tiletype is encountered OR y >= this.height OR stripHeight >= 4095 (12-bit limit) OR this tile is a slope
					if (indexer >= waterMeshTiles.Count)
						indexer = waterMeshTiles.Count - 1;
					if (x == this.width || stripWidth >= TwelveBitLimit || waterMeshTiles[indexer] != tileType || (tileType & 4) > 0) {
						// then: if not solid, add to greedyTiles
						if (tileType != 1) {
							uint data = tileType;
							data |= stripWidth << 16;
							greedyTiles.Add(key, data);
						}
						break;
					}
					else
						stripWidth++;
				}
				// new loop starts from the end point of the previous one OR, if x reaches the cap, from the start of the next line, therefore no tiles are missed.
			}
		}

		// merging tiles vertically
		for (int x = 0; x < this.width; x++) {
			for (int y = waterStartPoint; y < this.height; y++) {
				Vector2i key = new Vector2i(x, y);
				if (greedyTiles.TryGetValue(key, out uint data)) {
					byte tileType = (byte)(data & 15);
					uint height = 1;
					uint width = (data & WidthMask) >> 16;
					for (int y1 = y + 1; y1 < this.height; y1++) {
						if (height < TwelveBitLimit && greedyTiles.TryGetValue(new (x, y1), out uint compareData)
							&& (byte)(compareData & 15) == tileType && ((compareData & WidthMask) >> 16) == width && (tileType & 4) == 0) {
							greedyTiles.Remove(new (x, y1));
							height++;
						}
						else
							break;
					}
					data |= height << 4;
					greedyTiles[key] = data;
				}
			}
		}

		foreach (KeyValuePair<Vector2i, uint> greedyTile in greedyTiles) {
			byte tileType = (byte)(greedyTile.Value & 15);
			uint height = (greedyTile.Value & HeightMask) >> 4;
			uint width = (greedyTile.Value & WidthMask) >> 16;
			int x = greedyTile.Key.x;
			int y = greedyTile.Key.y;
			float x0 = x;// + 0.1f;
			float y0 = -y;// - 0.1f;
			float x1 = x + width;// - 0.1f;
			float y1 = -y - height;// + 0.1f;

			int waterY = this.data.waterHeight - this.height;
			float cutoffY0 = waterY + 0.5f;
			bool addWater = y1 <= waterY;
			bool isTopOfwater = y0 >= cutoffY0;

			// tiletypes we need: air, solid, slope
			if (!addWater)
				continue;
			if (tileType == 0) { // if it's air, we add full water
				this.waterMesh.AddQuad(
					new Vertex(x0, isTopOfwater ? cutoffY0 : y0, Themes.RoomWater),
					new Vertex(x1, isTopOfwater ? cutoffY0 : y0, Themes.RoomWater),
					new Vertex(x1, y1, Themes.RoomWater),
					new Vertex(x0, y1, Themes.RoomWater)
				);
			}
			else { // otherwise, it's a slope
				float x2 = x + 0.5f;
				float y2 = -y - 0.5f;
				switch (tileType & 3) {
					case 0:
						if (isTopOfwater)
							this.waterMesh.AddQuad(
								new Vertex(x1, y1, Themes.RoomWater),
								new Vertex(x0, y1, Themes.RoomWater),
								new Vertex(x2, y2, Themes.RoomWater),
								new Vertex(x1, y2, Themes.RoomWater)
							);
						else 
							this.waterMesh.AddTriangle(
								new Vertex(x1, y1, Themes.RoomWater),
								new Vertex(x0, y1, Themes.RoomWater),
								new Vertex(x1, y0, Themes.RoomWater)
							);
					break;
					case 1:
						if (isTopOfwater)
							this.waterMesh.AddTriangle(
								new Vertex(x1, y2, Themes.RoomWater),
								new Vertex(x2, y2, Themes.RoomWater),
								new Vertex(x1, y1, Themes.RoomWater)
							);
						else
							this.waterMesh.AddTriangle(
								new Vertex(x1, y0, Themes.RoomWater),
								new Vertex(x0, y0, Themes.RoomWater),
								new Vertex(x1, y1, Themes.RoomWater)
							);
					break;
					case 2:
						if (isTopOfwater)
							this.waterMesh.AddQuad(
								new Vertex(x0, y1, Themes.RoomWater),
								new Vertex(x1, y1, Themes.RoomWater),
								new Vertex(x2, y2, Themes.RoomWater),
								new Vertex(x0, y2, Themes.RoomWater)
							);
						else
							this.waterMesh.AddTriangle(
								new Vertex(x0, y1, Themes.RoomWater),
								new Vertex(x1, y1, Themes.RoomWater),
								new Vertex(x0, y0, Themes.RoomWater)
							);
					break;
					case 3:
						if (isTopOfwater)
							this.waterMesh.AddTriangle(
								new Vertex(x0, y2, Themes.RoomWater),
								new Vertex(x2, y2, Themes.RoomWater),
								new Vertex(x0, y1, Themes.RoomWater)
							);
						else
							this.waterMesh.AddTriangle(
								new Vertex(x0, y0, Themes.RoomWater),
								new Vertex(x1, y0, Themes.RoomWater),
								new Vertex(x0, y1, Themes.RoomWater)
							);
					break;
				}
			}
		}

		this.waterRenderable = new MeshRenderable(this.waterMesh, Preload.RoomShader, [
				new (0, 2, VertexAttribPointerType.Float, false, (uint) sizeof(Vertex), (void*) 0),
				new (1, 4, VertexAttribPointerType.Float, false, (uint) sizeof(Vertex), (void*) (sizeof(float) * 2))
			], [ "projection", "model", "tintColor", "tintStrength" ]);
	}

	protected unsafe virtual void GenerateMesh() {
		this.roomMesh.Clear();
		this.allShortcutEntrances.Clear();

		List<byte> roomMeshTiles = [];
		// 0000 = nothing
		// 0001 = solid
		// 0010 = shortcutentrance - NOTE! though shortcutentrances and slopes aren't exactly greedy-meshable, they - unlike poles - cannot share any tile.
		// x100 = slope 0 - top, left - NOTE! for generating meshes, keep in mind that this describes the solid slope, not the air slope, which is the part that is meshed.
		// x101 = slope 1 - bottom, left
		// x110 = slope 2 - top, right
		// x111 = slope 3 - bottom, right
		// 1xxx = layer 2 solid
		List<byte> overlappingTiles = [];	// poles, shortcutdots, platforms; in general harder to greedy-mesh. In fact, let's just not.
		// 0000 = nothing
		// 0001 = shortcutdot
		// 0010 = pole H
		// 0100 = pole V
		// 1000 = platform
		Dictionary<Vector2i, uint> greedyTiles = [];
		// greedyTile
		// contains: startX, startY, width, height, type
		// Dictionary<Vector2i, uint> greedyTiles
		// Vector2i = startX and startY
		// uint = ____xxxxxxxxxxxxyyyyyyyyyyyyzzzz
		// x = width = (uint & 268369920) >> 16
		// y = height = (uint & 65520) >> 4
		// z = type = uint & 15

		for (int x = 0; x < this.width; x++) {
			for (int y = 0; y < this.height; y++) {
				uint tile = this.GetTile(x, y);
				uint type = tile & 15;

				if (type == 1)
					roomMeshTiles.Add(1); // add x0001 ==> type = solid
				else if (type == 4) {
					roomMeshTiles.Add(2); // add x0010 ==> type = shortcutentrance;
					this.allShortcutEntrances.Add(new (x, y));
				}
				else {
					byte bgSolidFlag = (byte)((tile & FLAG_BACKGROUND_SOLID) > 0 ? 8 : 0); // flag x?xxx true if bgsolid

					if (type == 2) {
						uint direction = (tile >> 10) & 3;
						if (direction == 0)
							roomMeshTiles.Add((byte)(4 | bgSolidFlag)); // add x?100 ==> type = slope 0
						else if (direction == 1)
							roomMeshTiles.Add((byte)(5 | bgSolidFlag)); // add x?101 ==> type = slope 1
						else if (direction == 2)
							roomMeshTiles.Add((byte)(6 | bgSolidFlag)); // add x?110 ==> type = slope 2
						else if (direction == 3)
							roomMeshTiles.Add((byte)(7 | bgSolidFlag)); // add x?111 ==> type = slope 3
					}
					else
						roomMeshTiles.Add(bgSolidFlag); // add x?000 ==> type =? bgsolid
				}

				byte overlappingTileVal = 0;
				if ((tile & FLAG_SHORTCUT) > 0 && tile != 4)
					overlappingTileVal |= 1; // 0001 = shortcutdot
				if (type != 1) {
					if ((tile & FLAG_HORIZONTAL_POLE) > 0)
						overlappingTileVal |= 2; // 0010 = pole H
					if ((tile & FLAG_VERTICAL_POLE) > 0)
						overlappingTileVal |= 4; // 0100 = pole V
					if (type == 3)
						overlappingTileVal |= 8; // 1000 = platform
				}
				overlappingTiles.Add(overlappingTileVal);
			}
		}

		// merging horizontally
		for (int y = 0; y < this.height; y++) {
			for (int x = 0; x < this.width;) {
				// first: get tiletype
				Vector2i key = new Vector2i(x, y);
				int indexer = x * this.height + y;
				byte tileType = roomMeshTiles[indexer];
				// then: look rightwards
				uint stripWidth = 1;
				x++;
				indexer += this.height;
				for (;x <= this.width; x++, indexer += this.height) {
					// until a nonmatching tiletype is encountered OR y >= this.height OR stripHeight >= 4095 (12-bit limit) OR this tile is a slope
					if (indexer >= roomMeshTiles.Count)
						indexer = roomMeshTiles.Count - 1;
					if (x == this.width || stripWidth >= TwelveBitLimit || roomMeshTiles[indexer] != tileType || (tileType & 4) > 0) {
						// then: if not solid, add to greedyTiles
						if (tileType != 1) {
							uint data = tileType;
							data |= stripWidth << 16;
							greedyTiles.Add(key, data);
						}
						break;
					}
					else
						stripWidth++;
				}
				// new loop starts from the end point of the previous one OR, if x reaches the cap, from the start of the next line, therefore no tiles are missed.
			}
		}

		// merging vertically
		for (int x = 0; x < this.width; x++) {
			for (int y = 0; y < this.height; y++) {
				Vector2i key = new Vector2i(x, y);
				if (greedyTiles.TryGetValue(key, out uint data)) {
					byte tileType = (byte)(data & 15);
					uint height = 1;
					uint width = (data & WidthMask) >> 16;
					for (int y1 = y + 1; y1 < this.height; y1++) {
						if (height < TwelveBitLimit && greedyTiles.TryGetValue(new (x, y1), out uint compareData)
							&& (byte)(compareData & 15) == tileType && ((compareData & WidthMask) >> 16) == width && (tileType & 4) == 0) {
							greedyTiles.Remove(new (x, y1));
							height++;
						}
						else
							break;
					}
					data |= height << 4;
					greedyTiles[key] = data;
				}
			}
		}

		foreach (KeyValuePair<Vector2i, uint> greedyTile in greedyTiles) {
			byte tileType = (byte)(greedyTile.Value & 15);
			uint height = (greedyTile.Value & HeightMask) >> 4;
			uint width = (greedyTile.Value & WidthMask) >> 16;
			int x = greedyTile.Key.x;
			int y = greedyTile.Key.y;
			float x0 = x;// + 0.1f;
			float y0 = -y;// - 0.1f;
			float x1 = x + width;// - 0.1f;
			float y1 = -y - height;// + 0.1f;

			Color? color = tileType switch {
				0 => Themes.RoomAir,
				2 => Themes.RoomShortcutEntrance,
				8 => Themes.RoomLayer2Solid,
				_ => null
			};
			if (color != null) { // if air, background or shortcutentrance, draw quad in the right color
				this.roomMesh.AddQuad(
					new Vertex(x0, y0, color.Value),
					new Vertex(x1, y0, color.Value),
					new Vertex(x1, y1, color.Value),
					new Vertex(x0, y1, color.Value)
				);
			}
			else { // otherwise, it's a slope
				float x2 = x + 0.5f;
				float y2 = -y - 0.5f;
				color = (tileType & 8) > 0 ? Themes.RoomLayer2Solid : Themes.RoomAir;
				switch (tileType & 3) {
					case 0:
						this.roomMesh.AddTriangle(
							new Vertex(x1, y1, color.Value),
							new Vertex(x0, y1, color.Value),
							new Vertex(x1, y0, color.Value)
						);
					break;
					case 1:
						this.roomMesh.AddTriangle(
							new Vertex(x1, y0, color.Value),
							new Vertex(x0, y0, color.Value),
							new Vertex(x1, y1, color.Value)
						);
					break;
					case 2:
						this.roomMesh.AddTriangle(
							new Vertex(x0, y1, color.Value),
							new Vertex(x1, y1, color.Value),
							new Vertex(x0, y0, color.Value)
						);
					break;
					case 3:
						this.roomMesh.AddTriangle(
							new Vertex(x0, y0, color.Value),
							new Vertex(x1, y0, color.Value),
							new Vertex(x0, y1, color.Value)
						);
					break;
				}
			}
		}
		for (int x = 0; x < this.width; x++) {
			for (int y = 0; y < this.height; y++) {
				int idx = x * this.height + y;
				if (idx >= overlappingTiles.Count)
					break;
				if (overlappingTiles[idx] != 0) {
					byte type = overlappingTiles[idx];

					float x0 = x;
					float y0 = -y;
					float x1 = x + 1;
					float y1 = -y - 1;
					float x2 = (x0 + x1) * 0.5f;
					float y2 = (y0 + y1) * 0.5f;

					if ((type & 1) > 0) {
						this.roomMesh.AddQuad(x2, y2, 0.1875f, Themes.RoomShortcutDot);
					}
					if ((type & 2) > 0) {
						this.roomMesh.AddQuad(x2, y2, new Vector2(1f, 0.25f), Themes.RoomPole);
					}
					if ((type & 4) > 0) {
						this.roomMesh.AddQuad(x2, y2, new Vector2(0.25f, 1f), Themes.RoomPole);
					}
					if ((type & 8) > 0) {
						this.roomMesh.AddQuad(
							new Vertex(x0, y0, Themes.RoomPlatform),
							new Vertex(x1, y0, Themes.RoomPlatform),
							new Vertex(x1, y2, Themes.RoomPlatform),
							new Vertex(x0, y2, Themes.RoomPlatform)
						);
					}
				}
			}
		}

		foreach (Vector2i entrance in (Settings.ConnectionPoint.value == Settings.STConnectionPoint.Entrance) ? this.allShortcutEntrances : this.roomExits) {
			int direction = 0;
			int x = entrance.x;
			int y = entrance.y;
			float x0 = x + 0.25f;
			float y0 = -y - 0.25f;
			float x1 = x + 0.75f;
			float y1 = -y - 0.75f;
			float x2 = (x0 + x1) * 0.5f;
			float y2 = (y0 + y1) * 0.5f;
			if ((this.GetTile(x + 1, y) & FLAG_SHORTCUT) > 0) {
				direction = 1;
			}
			if ((this.GetTile(x, y - 1) & FLAG_SHORTCUT) > 0) {
				direction = direction != 0 ? 128 : 2;
			}
			if ((this.GetTile(x - 1, y) & FLAG_SHORTCUT) > 0) {
				direction = direction != 0 ? 128 : 3;
			}
			if ((this.GetTile(x, y + 1) & FLAG_SHORTCUT) > 0) {
				direction = direction != 0 ? 128 : 4;
			}
			Color color = Themes.RoomShortcutArrow;
			if (direction != 0) {
				if (direction == 1) {
					this.roomMesh.AddTriangle(
						new Vertex(x0, y0, color),
						new Vertex(x0, y1, color),
						new Vertex(x1, y2, color)
					);
				}
				else if (direction == 2) {
					this.roomMesh.AddTriangle(
						new Vertex(x0, y1, color),
						new Vertex(x1, y1, color),
						new Vertex(x2, y0, color)
					);
				}
				else if (direction == 3) {
					this.roomMesh.AddTriangle(
						new Vertex(x1, y0, color),
						new Vertex(x1, y1, color),
						new Vertex(x0, y2, color)
					);
				}
				else if (direction == 4) {
					this.roomMesh.AddTriangle(
						new Vertex(x0, y0, color),
						new Vertex(x1, y0, color),
						new Vertex(x2, y1, color)
					);
				}
			}
			else
				this.roomMesh.AddQuad(
					new Vertex(x0, y0, color),
					new Vertex(x1, y0, color),
					new Vertex(x1, y1, color),
					new Vertex(x0, y1, color)
				);
		}

		foreach (Vector2i entrance in this.denShortcutEntrances) {
			this.roomMesh.AddQuad(
				new Vertex(entrance.x + 0.25f, -entrance.y - 0.25f, Themes.RoomShortcutDen),
				new Vertex(entrance.x + 0.75f, -entrance.y - 0.25f, Themes.RoomShortcutDen),
				new Vertex(entrance.x + 0.75f, -entrance.y - 0.75f, Themes.RoomShortcutDen),
				new Vertex(entrance.x + 0.25f, -entrance.y - 0.75f, Themes.RoomShortcutDen)
			);
		}

		foreach (Vector2i entrance in this.allShortcutEntrances) {
			if (!this.denShortcutEntrances.Contains(entrance) & !this.allShortcutEntrances.Contains(entrance)) {
				int direction = 0;
				int x = entrance.x;
				int y = entrance.y;
				float x0 = x + 0.25f;
				float y0 = -y - 0.25f;
				float x1 = x + 0.75f;
				float y1 = -y - 0.75f;
				float x2 = (x0 + x1) * 0.5f;
				float y2 = (y0 + y1) * 0.5f;
				if ((this.GetTile(x + 1, y) & FLAG_SHORTCUT) > 0) {
					direction = 1;
				}
				if ((this.GetTile(x, y - 1) & FLAG_SHORTCUT) > 0) {
					direction = direction != 0 ? 128 : 2;
				}
				if ((this.GetTile(x - 1, y) & FLAG_SHORTCUT) > 0) {
					direction = direction != 0 ? 128 : 3;
				}
				if ((this.GetTile(x, y + 1) & FLAG_SHORTCUT) > 0) {
					direction = direction != 0 ? 128 : 4;
				}
				Color color = Themes.RoomShortcutArrow;
				if (direction != 0) {
					if (direction == 1) {
						this.roomMesh.AddTriangle(
							new Vertex(x0, y0, color),
							new Vertex(x0, y1, color),
							new Vertex(x1, y2, color)
						);
					}
					else if (direction == 2) {
						this.roomMesh.AddTriangle(
							new Vertex(x0, y1, color),
							new Vertex(x1, y1, color),
							new Vertex(x2, y0, color)
						);
					}
					else if (direction == 3) {
						this.roomMesh.AddTriangle(
							new Vertex(x1, y0, color),
							new Vertex(x1, y1, color),
							new Vertex(x0, y2, color)
						);
					}
					else if (direction == 4) {
						this.roomMesh.AddTriangle(
							new Vertex(x0, y0, color),
							new Vertex(x1, y0, color),
							new Vertex(x2, y1, color)
						);
					}
				}
				else {
					this.roomMesh.AddTriangle(
						new Vertex(x0, y0, color),
						new Vertex(x0, y1, color),
						new Vertex(x2, y2, color)
					);
					this.roomMesh.AddTriangle(
						new Vertex(x2, y0, color),
						new Vertex(x2, y1, color),
						new Vertex(x1, y2, color)
					);
				}
			}
		}

		this.roomRenderable = new MeshRenderable(this.roomMesh, Preload.RoomShader, [
				new (0, 2, VertexAttribPointerType.Float, false, (uint) sizeof(Vertex), (void*) 0),
				new (1, 4, VertexAttribPointerType.Float, false, (uint) sizeof(Vertex), (void*) (sizeof(float) * 2))
			], [ "projection", "model", "tintColor", "tintStrength" ]);
	}

	public virtual void DrawTerrain(Vector2 pos) {
		if (!this.visuals.hasTerrain || this.visuals.terrain.Count < 2) {
			return;
		}

		Immediate.Color(0f, 1f, 0f);
		bool drawingSegment = false;
		Vector2 prevPoint = this.visuals.terrain[0];
		float height = this.height * 20f;

		foreach (Vector2 point in this.visuals.terrain) {
			bool currentValid = point.y >= 0f && point.y <= height;

			if (currentValid) {
				if (!drawingSegment) {
					Immediate.Begin(Immediate.PrimitiveType.LINE_STRIP);
					drawingSegment = true;

					if (prevPoint.y < 0f || prevPoint.y > height) {
						float targetY = prevPoint.y < 0f ? 0f : height;
						float t = Mathf.InverseLerp(targetY, prevPoint.y, point.y);
						float intersectX = Mathf.Lerp(prevPoint.x, point.x, t);
						Immediate.Vertex(pos.x + intersectX / 20f, pos.y + targetY / 20f);
					}
				}
				Immediate.Vertex(pos.x + point.x / 20f, pos.y + point.y / 20f);
			}
			else {
				if (drawingSegment) {
					float targetY = point.y < 0f ? 0f : height;
					float t = Mathf.InverseLerp(targetY, prevPoint.y, point.y);
					float intersectX = Mathf.Lerp(prevPoint.x, point.x, t);
					Immediate.Vertex(pos.x + intersectX / 20f, pos.y + targetY / 20f);

					Immediate.End();
					drawingSegment = false;
				}
			}
			prevPoint = point;
		}

		if (drawingSegment) {
			Immediate.End();
		}
	}

	public virtual void DrawBlack(WorldWindow.RoomPosition positionType) {
		Immediate.Color(Themes.RoomSolid);
		if (this.data.hidden != 0) {
			Immediate.Alpha(0.5f);
		}

		Vector2 position = positionType == WorldWindow.RoomPosition.Canon ? this.CanonPosition : this.DevPosition;
		UI.FillRect(position.x, position.y - this.height, position.x + this.width, position.y);
	}

	private void DrawWater(Vector2 position) {
		Immediate.Color(Themes.RoomWater);
		if (!WorldWindow.VisibleDevItems) {
			UI.FillRect(position.x, position.y - this.height + MathF.Min(this.data.waterHeight + 0.5f, this.height), position.x + this.width, position.y - this.height);
			return;
		}

		Program.gl.Enable(EnableCap.Blend);
		foreach (RoomVisuals.WaterSpot spot in this.visuals.water) {
			Rect waterRect = Rect.FromSize(position.x + spot.pos.x / 20f, position.y - this.height + spot.pos.y / 20f, spot.size.x / 20f, spot.size.y / 20f);
			UI.FillRect(waterRect);
		}
		Program.gl.Disable(EnableCap.Blend);
	}

	public virtual void Draw(WorldWindow.RoomPosition positionType) {
		if (Settings.DEBUGRoomWireframe) {
			Program.gl.PolygonMode(GLEnum.FrontAndBack, GLEnum.Line);
		}
		Vector2 renderedPosition = positionType == WorldWindow.RoomPosition.Canon ? this.CanonPosition : this.DevPosition;

		if (!this.valid) {
			this.DrawInvalidRoom(renderedPosition);
			return;
		}

		this.DrawRoomMeshes(renderedPosition, positionType, this.GetTintColor());

		if (positionType == WorldWindow.PositionType) {
			if (WorldWindow.VisibleDevItems)
				this.DrawRoomDevObjects(renderedPosition);

			this.DrawRoomShortcuts(renderedPosition);
		}

		Vector2 localMouse = WorldWindow.worldMouse - renderedPosition;
		bool hovered = localMouse.x >= 0f && localMouse.y <= 0f && localMouse.x <= this.width && localMouse.y >= -this.height;
		Color outlineColor = hovered ? Themes.RoomBorderHighlight : Themes.RoomBorder;
		if (this.fileModified)
			outlineColor = Color.Lerp(outlineColor, Themes.TextWarn, 0.4f); // REVIEW - make this more readable when the border is air
		if (this.renderedImages.Count != 0)
			outlineColor = Color.Lerp(outlineColor, Themes.TextWarn, 0.4f);
		Immediate.Color(outlineColor);
		UI.StrokeRect(renderedPosition.x, renderedPosition.y, renderedPosition.x + this.width, renderedPosition.y - this.height);

		this.DrawName(renderedPosition);
	}

	public void DrawName(Vector2 renderedPosition) {
		if (WorldWindow.VisibleRoomNames) {
			Vector2 size = UI.font.Measure(this.name, 2f);
			Immediate.Color(Themes.RoomSolid);
			UI.FillRect(renderedPosition.x, renderedPosition.y, renderedPosition.x + size.x + 0.4f, renderedPosition.y + size.y + 0.2f);
			Immediate.Color(Themes.RoomAir);
			UI.font.Write(this.name, renderedPosition.x + 0.2f, renderedPosition.y + 0.2f, 2f, Font.Align.BottomLeft);
		}
	}

	public virtual void PostDraw(WorldWindow.RoomPosition positionType) {
		Vector2 renderedPosition = positionType == WorldWindow.RoomPosition.Canon ? this.CanonPosition : this.DevPosition;

		if (this.conditional.conditions.Count != 0)
			this.DrawTimelineIcons(renderedPosition);

		this.DrawStateIcons(renderedPosition, this.width);

		if (WorldWindow.VisibleTagIcons)
			this.DrawTagIcons(renderedPosition);
		
		if (WorldWindow.VisibleNodeIndices)
			this.DrawNodeIndices(renderedPosition);
	}

	protected void DrawInvalidRoom(Vector2 renderedPosition) {
		Immediate.Color(1f, 0f, 0f);
		Immediate.Begin(Immediate.PrimitiveType.LINES);
		Immediate.Vertex(renderedPosition.x, renderedPosition.y);
		Immediate.Vertex(renderedPosition.x + this.width, renderedPosition.y - this.height);
		Immediate.Vertex(renderedPosition.x + this.width, renderedPosition.y);
		Immediate.Vertex(renderedPosition.x, renderedPosition.y - this.height);
		Immediate.End();

		UI.StrokeRect(renderedPosition.x, renderedPosition.y, renderedPosition.x + this.width, renderedPosition.y - this.height);

		this.DrawTimelineIcons(renderedPosition);
	}

	public void DrawRoomMeshes(Vector2 renderedPosition, WorldWindow.RoomPosition positionType, Color tint) {
		Program.gl.Enable(EnableCap.Blend);
		// TODO - make sure room highlighting is separated by replaceRooms
		if (WorldWindow.highlightRoom != null && WorldWindow.highlightRoom != this) {
			tint *= 0.25f;
		}

		float alpha = this.data.hidden != 0 ? 0.5f : tint.a;
		if (positionType != WorldWindow.PositionType) {
			alpha *= 0.5f;
		}

		Vector2 matrixPos = WorldWindow.cameraOffset;
		Vector2 matrixScale = WorldWindow.cameraScale * Main.screenBounds;

		if (this.roomRenderable != null)
			FullDraw(this.roomRenderable, matrixPos, matrixScale, renderedPosition, new(tint.r, tint.g, tint.b, alpha), Settings.RoomTintStrength);

		if (this.data.waterHeight != -1) {
			if (!this.data.waterInFront && this.waterRenderable != null) {
				Color color = Themes.RoomWater;
				if (this.waterRenderable != null)
					FullDraw(this.waterRenderable, matrixPos, matrixScale, renderedPosition, color, 0f);
			}
			else
				this.DrawWater(renderedPosition);
		}
		if (WorldWindow.VisibleDevItems) {
			this.DrawTerrain(new Vector2(renderedPosition.x, renderedPosition.y - this.height));
		}
		if (Settings.DEBUGRoomWireframe) {
			Program.gl.PolygonMode(GLEnum.FrontAndBack, GLEnum.Fill);
		}
		Program.gl.Disable(EnableCap.Blend);
	}

	protected void DrawRoomDevObjects(Vector2 renderedPosition) {
		foreach (DevObject devObject in this.data.objects) {
			devObject.Draw(renderedPosition + new Vector2(0f, -this.height));
		}
	}

	public void DrawRoomShortcuts(Vector2 renderedPosition) {
		float clippedSelectorScale = Math.Min(WorldWindow.SelectorScale, 10f);
		for (int i = 0; i < this.roomExits.Count; i++) {
			Vector2 exitPos = this.RoomPositionToWorldPosition(this.roomExitPaths[this.roomExits[i]].path.StartPosition, renderedPosition);
			Vector2 entrancePos = this.RoomPositionToWorldPosition(this.roomExitPaths[this.roomExits[i]].path.EndPosition, renderedPosition);
			bool entranceIsShortcutEntrance = this.roomExitPaths[this.roomExits[i]].endType == RoomPathEndType.shortcutEntrance;
			bool connected = this.AnyConnectionConnectedTo((uint) i);
			bool thisRoomExitHovered = WorldWindow.shortcutRoom == this && WorldWindow.hoveredRoomExit == i;

			// Shortcut Entrance
			Immediate.Color(connected ? Themes.RoomConnection : Themes.RoomShortcutRoom);
			if (entranceIsShortcutEntrance) {
				if (WorldWindow.changeConnectBehaviour)
					UI.StrokeCircle(entrancePos, clippedSelectorScale * (thisRoomExitHovered ? 1.5f : 1f) * (connected ? 0.5f : 1f) * 0.25f, 8);
				else
					UI.FillCircle(entrancePos, clippedSelectorScale * (thisRoomExitHovered ? 1.5f : 1f) * (connected ? 0.5f : 1f) * 0.25f, 8);
			}

			// Room Exit
			if (WorldWindow.changeConnectBehaviour || !entranceIsShortcutEntrance)
				UI.FillCircle(exitPos, clippedSelectorScale * (thisRoomExitHovered ? 1.5f : 1f) * (connected ? 0.5f : 1f) * 0.25f, 8);
			else
				UI.StrokeCircle(exitPos, clippedSelectorScale * (thisRoomExitHovered ? 1.5f : 1f) * (connected ? 0.5f : 1f) * 0.25f, 8);

			// Find the index of the connection associated with this RoomExit (if it's connected to something)
			int getConnectionIndex = 0;
			bool connectionFound = false;
			if (connected) {
				for (int j = 0; j < this.connections.Count; j++) {
					int connection = this.connections[j].roomA == this ? (int) this.connections[j].roomAExitID : (int) this.connections[j].roomBExitID;
					if (connection == i) {
						connectionFound = true;
						getConnectionIndex = j;
						break;
					}
				}
			}

			// Draws shortcutpath if either the associated exit or connection is hovered over.
			bool shouldBeHighlighted = (thisRoomExitHovered || connectionFound && this.connections[getConnectionIndex].Hovered) && WorldWindow.hoveredShortcutEntrance == -1;
			if (shouldBeHighlighted || Input.Pressed(Keys.ShowShortcuts)) {
				if (this.roomExitPaths.TryGetValue(this.roomExits[i], out RoomConnection result)) {
					DrawRoomPath(renderedPosition, result, thisRoomExitHovered, shouldBeHighlighted);
				}
			}
		}

		if (Settings.DEBUGVisibleShortcutEntranceData) {
			foreach ((RoomConnection connection, bool isMatchedWithRoomExit) in this.shortcutEntrancePaths.Values) {
				Immediate.Color(isMatchedWithRoomExit ? Color.Black : connection.endType switch {
					RoomPathEndType.deadend => new Color(1, 0, 0),
					RoomPathEndType.shortcutEntrance => new Color(1, 1, 1),
					RoomPathEndType.den => new Color(1, 1, 0),
					RoomPathEndType.scavengerDen => new Color(0, 1, 0),
					RoomPathEndType.roomExit => new Color(0.5f, 0.5f, 1),
					RoomPathEndType.wackAMoleHole => new Color(0.2f, 0.4f, 0.6f),
					_ => Color.Black
				});
				UI.StrokeCircle(this.RoomPositionToWorldPosition(connection.path.StartPosition, renderedPosition), isMatchedWithRoomExit ? 0.25f : 2f, 8);
				Immediate.Color(isMatchedWithRoomExit ? Color.Black : Color.Magenta);
				UI.StrokeCircle(this.RoomPositionToWorldPosition(connection.path.EndPosition, renderedPosition), isMatchedWithRoomExit ? 0.25f : 1f, 8);
			}
		}
		// this bit handles the case where:
		// a shortcut entrance that connects to a roomexit, without said roomexit connecting back to the same entrance
		for (int i = 0; i < this.allShortcutEntrancePoints.Count; i++) {
			bool thisShortcutEntranceHovered = WorldWindow.shortcutRoom == this && WorldWindow.hoveredShortcutEntrance == i;
			if (this.shortcutEntrancePaths.TryGetValue(this.allShortcutEntrancePoints[i], out (RoomConnection connection, bool isMatchedWithRoomExit) value)) {
				bool entranceConnectedToRoomExit = value.connection.endType == RoomPathEndType.roomExit;
				if (!value.isMatchedWithRoomExit && entranceConnectedToRoomExit) {
					Vector2 entrancePos = this.RoomPositionToWorldPosition(this.shortcutEntrancePaths[this.allShortcutEntrancePoints[i]].Item1.path.StartPosition, renderedPosition);
					Vector2 exitPos = this.RoomPositionToWorldPosition(this.shortcutEntrancePaths[this.allShortcutEntrancePoints[i]].Item1.path.EndPosition, renderedPosition);
					uint exitID = this.GetRoomExitIDFromShortcut((uint) i);
					bool roomExitIsConnected = this.AnyConnectionConnectedTo(exitID);

					// Shortcut Entrance
					Immediate.Color(roomExitIsConnected ? Themes.RoomConnection : Themes.RoomShortcutRoom);
					if (WorldWindow.changeConnectBehaviour) {
						UI.StrokeCircle(entrancePos, clippedSelectorScale * (thisShortcutEntranceHovered ? 1.5f : 1f) * (roomExitIsConnected ? 0.5f : 1f) * 0.25f, 8);
						UI.FillCircle(exitPos, clippedSelectorScale * (thisShortcutEntranceHovered ? 1.5f : 1f) * (roomExitIsConnected ? 0.5f : 1f) * 0.25f, 8);
					}
					else {
						UI.FillCircle(entrancePos, clippedSelectorScale * (thisShortcutEntranceHovered ? 1.5f : 1f) * (roomExitIsConnected ? 0.5f : 1f) * 0.25f, 8);
						UI.StrokeCircle(exitPos, clippedSelectorScale * (thisShortcutEntranceHovered ? 1.5f : 1f) * (roomExitIsConnected ? 0.5f : 1f) * 0.25f, 8);
					}

					// Draws shortcutpath if the connection is hovered over. (since a roomexit isn't related to this entrance
					// (otherwise it'd have been drawn with the roomExits), there is no exit to hover over that should highlight this shortcut entrance)
					if (thisShortcutEntranceHovered || Input.Pressed(Keys.ShowShortcuts)) {
						DrawRoomPath(renderedPosition, value.connection, thisShortcutEntranceHovered, thisShortcutEntranceHovered);
					}
				}
			}
		}
	}

	public virtual void DrawEmptyDens(Vector2 renderedPosition) {
		for (int i = 0; i < this.denShortcutEntrances.Count; i++) {
			bool denHovered = WorldWindow.denRoom == this && WorldWindow.hoveredDen == i;
			if (this.dens[i].creatures.Count == 0 && !denHovered)
				DrawDen(this.dens[i], renderedPosition.x + this.denShortcutEntrances[i].x, renderedPosition.y - this.denShortcutEntrances[i].y, denHovered, WorldWindow.HoveringDraggable == this);
		}
	}

	public virtual void DrawOccupiedDens(Vector2 renderedPosition) {
		for (int i = 0; i < this.denShortcutEntrances.Count; i++) { // draw occupied dens after empty ones to avoid green dots appearing over images (unless hovering the relevant den)
			bool denHovered = WorldWindow.denRoom == this && WorldWindow.hoveredDen == i;
			if (this.dens[i].creatures.Count != 0 || denHovered)
				DrawDen(this.dens[i], renderedPosition.x + this.denShortcutEntrances[i].x, renderedPosition.y - this.denShortcutEntrances[i].y, denHovered, WorldWindow.HoveringDraggable == this);
		}
	}

	protected void DrawTimelineIcons(Vector2 renderedPosition) {
		if (WorldWindow.VisibleTimelineIcons) {
			List<Condition> relevantConditions = [];
			foreach (Condition condition in this.conditional.conditions) {
				if (condition.timeline.timelineType != TimelineType.All || condition.preProcessors.items.Count != 0)
					relevantConditions.Add(condition);
			}
			float scale = WorldWindow.SelectorScale;
			float roomCenterY = renderedPosition.y - this.height * 0.5f;
			float iconsCenterY = renderedPosition.y - relevantConditions.Count * scale * 0.5f;
			iconsCenterY = Math.Max(roomCenterY, iconsCenterY);
			float startY = iconsCenterY + (relevantConditions.Count - 1) * scale * 0.5f;
			int i = 0;

			foreach (Condition condition in relevantConditions) {
				int j = 0;
				Immediate.Color(1f, 1f, 1f);
				float yVal = startY - (i * scale);
				float roomCenterX = renderedPosition.x + this.width * 0.5f;
				float iconsCenterX = renderedPosition.x + condition.timeline.timelines.Count * scale * 0.5f;
				iconsCenterX = Math.Min(roomCenterX, iconsCenterX);
				float startX = iconsCenterX - (condition.timeline.timelines.Count - 1) * scale * 0.5f;

				foreach (string timeline in condition.timeline.timelines) {
					UI.CenteredTexture(Mods.GetTimelineTexture(timeline), startX + (j * scale), yVal, scale);
					j++;
				}

				if (condition.timeline.timelines.Count > 0 && condition.timeline.timelineType == TimelineType.Except) {
					Immediate.Color(1f, 0f, 0f);
					UI.Line(startX - 0.5f * scale, yVal, startX + (condition.timeline.timelines.Count - 0.5f) * scale, yVal, scale * 4f);
				}

				if (condition.preProcessors.items.Count != 0) {
					Immediate.Color(1f, 1f, 0f);
					float x0 = startX - 0.4f * scale;
					float y0 = yVal + 0.5f * scale;
					float y1 = yVal - 0.5f * scale;
					UI.Line(x0, y0, x0, y1, scale * 3f);
				}

				i++;
			}
		}
	}

	// TODO - add icons for nowarp, batfly migration blockage, etc.
	protected void DrawStateIcons(Vector2 renderedPosition, int width) {
		List<(string, Color)> iconsToDraw = [];

		if (this.fileModified)
			iconsToDraw.Add(("Page", Themes.TextWarn));
		if (this.data.lockState != RoomLockState.none)
			iconsToDraw.Add(("Lock", Themes.TextHighlight));
		
		float rightX = renderedPosition.x + width;
		float topY = renderedPosition.y;
		int displacement = 0;
		float textureSize = 7f;
		foreach ((string atlasUV, Color color) in iconsToDraw) {
			UVRect itemRect = new UVRect(rightX - textureSize - displacement * textureSize, topY - textureSize, rightX - displacement * textureSize, topY).AtlasUV(atlasUV);
			UI.UVTexture(itemRect, textureColor: color);
			displacement++;
		}
	}

	protected void DrawTagIcons(Vector2 renderedPosition) {
		float scale = WorldWindow.SelectorScale * 1.4f;

		List<Texture> tagIconsToDraw = [];
		foreach (string tag in this.data.tags) {
			Texture? result = Mods.GetRoomTagTexture(tag);
			if (result != null)
				tagIconsToDraw.Add(result);
		}
		
		int i = 0;
		Immediate.Color(1f, 1f, 1f);
		float centerX = renderedPosition.x + Math.Max(this.width * 0.5f, this.width - tagIconsToDraw.Count * scale * 0.5f);
		float startX = centerX - (tagIconsToDraw.Count - 1f) * scale * 0.5f;

		float yVal = renderedPosition.y - Math.Max(this.height * 0.5f, this.height - scale * 0.5f);

		foreach (Texture texture in tagIconsToDraw) {
			Immediate.Color(1f, 1f, 1f);
			UI.CenteredTexture(texture, startX + (i * scale), yVal, scale);
			i++;
		}
	}

	protected virtual void DrawNodeIndices(Vector2 renderedPosition) {
		int index = 0;
		Vector2 roomOffset = renderedPosition + Vector2.NegY * 0.5f;
		void DrawNode(Vector2i nodePosition, Color color) {
			Immediate.Color(Themes.Background);
			Immediate.Alpha(0.5f);
			UI.FillRect(Rect.FromSize(new Vector2(roomOffset.x + nodePosition.x, roomOffset.y - nodePosition.y) - (Vector2.One * WorldWindow.SelectorScale * 0.375f), Vector2.One * WorldWindow.SelectorScale * 0.75f));
			Immediate.Color(color);
			Immediate.Alpha(1f);
			UI.font.Write($"{index}", roomOffset.x + nodePosition.x, roomOffset.y - nodePosition.y, WorldWindow.SelectorScale * 0.75f, Font.Align.MiddleCenter);
			index++;
		}
		foreach (RoomConnection connection in this.roomExitPaths.Values)
			DrawNode(connection.path.EndPosition, Themes.RoomConnectionHover);
		foreach (Vector2i nodePosition in this.denShortcutEntrances)
			DrawNode(nodePosition, Themes.RoomShortcutDen);
		foreach (Vector2i nodePosition in this.scavengerHoles)
			DrawNode(nodePosition, Color.Lerp(Themes.Layer0Color, Color.White, 0.3f));
		List<Vector2i> drawnPositions = [];
		foreach (Vector2i nodePosition in this.roomBorderExits) {
			Vector2i pos = nodePosition;
			if (drawnPositions.Contains(nodePosition))
				pos += new Vector2i(nodePosition.x == this.width - 1 ? -1 : 1, 0);
			DrawNode(pos, Themes.RoomAir);
			drawnPositions.Add(pos);
		}
		foreach (Vector2i nodePosition in this.batflyHives)
			DrawNode(nodePosition, Themes.RoomLayer2Solid);
	}

	public static void DrawRoomPath(Vector2 position, RoomConnection connectionPathToDraw, bool isHovered, bool isHighlighted) {
		Vector2 positionOffset = position + new Vector2(0.5f, -0.5f);
		Immediate.Color(isHovered ? Themes.RoomConnectionHover : Themes.RoomConnection);
		if (WorldWindow.changeConnectBehaviour && isHighlighted && WorldWindow.cameraScale < 75f) {
			bool drawnExit = false;
			foreach (Vector2i dot in connectionPathToDraw.path.Path) { // DRAWING SHORTCUT PATH, STARTS FROM ROOMEXIT, WHICH IS WHY IT DRAWS THE FIRST ORB BIGGER
				UI.FillCircle(dot * new Vector2(1, -1) + positionOffset, drawnExit ? 0.4f : 0.5f, 8);
				drawnExit = true;
			}
		}
		else {
			Vector2i lastDir = Vector2i.Zero;
			Vector2i lastPos = Vector2i.Zero;
			Vector2i newDir;
			Vector2i pointA;
			Vector2i pointB;
			for (int j = 1; j < connectionPathToDraw.path.Path.Length; j++) {
				pointA = connectionPathToDraw.path.Path[j - 1] * new Vector2i(1, -1);
				pointB = connectionPathToDraw.path.Path[j] * new Vector2i(1, -1);
				newDir = pointB - pointA;
				if (lastDir == Vector2i.Zero) {
					lastDir = newDir;
					lastPos = pointA;
				}
				else if (newDir != lastDir) {
					UI.Line(lastPos + positionOffset, pointA + positionOffset);
					lastPos = pointA;
					lastDir = newDir;
				}
				if (j == connectionPathToDraw.path.Path.Length - 1) {
					UI.Line(lastPos + positionOffset, pointB + positionOffset);
				}
			}
		}
	}

	//REVIEW - it's currently possible to add creatures with conditionals that will never appear
	// (such as, a lizard spawning in Hunter's timeline, but the room being hidden in Hunter)
	public static void DrawDen(Den den, float x, float y, bool hovered, bool roomHovered, Timeline? timelineFilter = null) {
		bool denEmpty = true;
		bool drawnDen = false;

		float scale = WorldWindow.SelectorScale * (hovered ? 1.5f : 1f);
		int drawnCreatures = 0;
		List<DenLineage> visibleLineages = den.creatures.FindAll(d => d.condition.timeline.OverlapsWith(WorldWindow.VisibleTimeline) && (timelineFilter == null || d.condition.timeline.OverlapsWith(timelineFilter)));
		for (int i = 0; i < visibleLineages.Count; i++) {
			DenCreature creature = visibleLineages[i];
			if (creature.type.IsNullOrEmpty() && creature.lineageTo == null) {
				drawnCreatures++;
				continue;
			}
			if (creature is DenLineage denLineage && !denLineage.condition.timeline.OverlapsWith(WorldWindow.VisibleTimeline))
				continue;

			float rectX = x + drawnCreatures * scale - (visibleLineages.Count - 1f) * 0.5f * scale + 0.5f;
			float rectY = y - 0.5f;

			if (!creature.type.IsNullOrEmpty()) {
				denEmpty = false;
			}
			if (WorldWindow.cameraScale < 1000f || roomHovered) {
				drawnDen = true;
				Immediate.Color(1f, 1f, 1f);
				if (!denEmpty && !creature.type.IsNullOrEmpty()) {
					UI.CenteredTexture(Mods.GetCreatureTexture(creature.type), rectX, rectY, scale);
				}
				if (creature.lineageTo == null) {
					UI.font.Write(creature.count.ToString(), rectX + scale * 0.25f, rectY - scale * 0.5f, 0.5f * scale, Font.Align.MiddleCenter);
				}
				else {
					while (creature.lineageTo != null) {
						float chance = creature.lineageChance;
						creature = creature.lineageTo;
						rectY -= scale;
						if (!creature.type.IsNullOrEmpty()) {
							UI.CenteredTexture(Mods.GetCreatureTexture(creature.type), rectX, rectY, scale);
						}
						UI.font.Write((int) (chance * 100f) + "%", rectX + scale * 0.25f, rectY + scale + 0.1f - scale * 0.5f, 0.3f * scale, Font.Align.MiddleCenter);
					}
				}
			}
			drawnCreatures++;
		}
		if (!drawnDen && (!denEmpty || denEmpty && WorldWindow.cameraScale < 400f || roomHovered)) {
			Immediate.Color(Themes.RoomShortcutDen);
			UI.FillCircle(x + 0.5f, y - 0.5f, scale * 0.25f, 8);
		}
	}

	public Color GetTintColor() {
		switch (WorldWindow.ColorType) {

			case WorldWindow.RoomColors.Layer:
				return this.data.layer switch {
					0 => Themes.Layer0Color,
					1 => Themes.Layer1Color,
					2 => Themes.Layer2Color,
					_ => Color.White,
				};

			case WorldWindow.RoomColors.Subregion: {
				if (this.data.subregion <= -1) {
					return WorldWindow.region.overrideSubregionColors.TryGetValue(-1, out Color value) ? value : Settings.NoSubregionColor;
				}
				else {
					if (WorldWindow.region.overrideSubregionColors.TryGetValue(this.data.subregion, out Color value)) {
						return value;
					}
					else {
						return Settings.SubregionColors.Value.Length == 0
							? Settings.NoSubregionColor
							: Settings.SubregionColors.Value[this.data.subregion % Settings.SubregionColors.Value.Length];
					}
				}
			}

			default:
				return Color.White;
		}
	}

	#endregion
}