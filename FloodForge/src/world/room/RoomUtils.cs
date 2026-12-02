using System.Text;
using StbImageWriteSharp;
using Stride.Core.Extensions;

namespace FloodForge.World;

public static class RoomUtils {
	public static void ExportGeometry(Room room) {
		string geoPath = PathUtil.FindOrAssumeFile(WorldWindow.region.exportRoomsPath, WorldWindow.region.roomFilesLowerCase switch  { null => room.name, true => room.name.ToLowerInvariant(), false => room.name.ToUpperInvariant() } + ".txt");
		if (room.path.IsNullOrEmpty())
			room.path = geoPath;
		Logger.Info($"exporting {room.name} room geometry to path: {geoPath}");
		if (geoPath.IsNullOrEmpty() || room.name.StartsWith("GATE")) {
			Logger.Info($"{(geoPath.IsNullOrEmpty() ? "geoPath null; " : "")}{(room.name.StartsWith("GATE") ? "gate; " : "")}Trying to use path: {room.path.Split("Rain World")[^1]}");
			geoPath = room.path;
		}
		FloodForge.Backup.File(geoPath);

		StringBuilder geo = new StringBuilder();

		geo.AppendLine(room.name);
		geo.Append($"{room.width}*{room.height}");
		if (room.data.waterHeight != -1) {
			geo.Append($"|{room.data.waterHeight}|{(room.data.waterInFront ? "1" : "0")}");
		}
		geo.Append("\n");
		geo.AppendLine("0.0000*1.0000|0|0");

		for (int i = 0; i < room.data.cameras.Count; i++) {
			if (i > 0) geo.Append("|");
			geo.Append($"{Mathf.RoundToInt(room.data.cameras[i].position.x)},{Mathf.RoundToInt(room.data.cameras[i].position.y)}");
		}
		geo.Append("\n");

		geo.AppendLine($"Border: {(room.data.enclosedRoom ? "Solid" : "Passable")}");

		for (int x = 0; x < room.width; x++) {
			for (int y = 0; y < room.height; y++) {
				uint tile = room.GetTile(x, y);
				if ((tile & Room.FLAG_ROCK) > 0) geo.Append($"0,{x + 1},{y + 1}|");
				if ((tile & Room.FLAG_SPEAR) > 0) geo.Append($"1,{x + 1},{y + 1}|");
			}
		}
		geo.Append("\n\n\n\n0\n\n");

		for (int x = 0; x < room.width; x++) {
			for (int y = 0; y < room.height; y++) {
				uint tile = room.GetTile(x, y);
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
		for (int i = 0; i < room.data.cameras.Count; i++) {
			if (i > 0) cameraAnglesLine += "|";
			RoomData.Camera c = room.data.cameras[i];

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

		room.fileModified = false;
		room.visuals.terrainNeedsRefresh = true;
		room.visuals.waterNeedsRefresh = true;
		room.visuals.Refresh();

		string? settingsPath = PathUtil.FindFile(WorldWindow.region.exportRoomsPath, room.name + "_settings.txt");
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
			IEnumerable<IGrouping<string, ISaveableObject>> activeObjects = room.data.objects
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

		settingsPath ??= PathUtil.Combine(WorldWindow.region.exportRoomsPath, room.name + "_settings.txt");
		using StreamWriter sw = new StreamWriter(settingsPath);
		sw.Write(before);
		if (!string.IsNullOrEmpty(placedObjectsLine)) {
			sw.Write("PlacedObjects: " + placedObjectsLine + "\n");
		}
		sw.Write(after);
	}

	public static void ExportProject(Room room, string filePath) {
		StringBuilder project = new StringBuilder();
		StringBuilder tlMatrix = new StringBuilder();

		project.Append("[");
		tlMatrix.Append("[");

		for (int x = -12; x < room.width + 12; x++) {
			if (x != -12) {
				project.Append(", ");
				tlMatrix.Append(", ");
			}

			project.Append("[");
			tlMatrix.Append("[");
			for (int y = -3; y < room.height + 5; y++) {
				if (y != -3) {
					project.Append(", ");
					tlMatrix.Append(", ");
				}

				uint geo = room.GetTile(x, y);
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
		project.AppendLine($"[#pos: point(0, 0), #rot: 0, #sz: point({room.width}, {room.height}), #col: 1, #Keys: [#m1: 0, #m2: 0, #w: 0, #a: 0, #s: 0, #d: 0, #r: 0, #f: 0, #z: 0, #m: 0], #lastKeys: [#m1: 0, #m2: 0, #w: 0, #a: 0, #s: 0, #d: 0, #r: 0, #f: 0, #z: 0, #m: 0], #lastTm: 0, #lightAngle: 180, #flatness: 1, #lightRect: rect(1000, 1000, -1000, -1000), #paintShape: \"pxl\"]");
		project.AppendLine($"[#timeLimit: 4800, #defaultTerrain: {(room.data.enclosedRoom ? "1" : "0")}, #maxFlies: 10, #flySpawnRate: 50, #lizards: [], #ambientSounds: [], #music: \"NONE\", #tags: [], #lightType: \"Static\", #waterDrips: 1, #lightRect: rect(0, 0, 1040, 800), #Matrix: []]");
		project.AppendLine($"[#mouse: 1, #lastMouse: 0, #mouseClick: 0, #pal: 1, #pals: [[#detCol: color( 255, 0, 0 )]], #eCol1: 1, #eCol2: 2, #totEcols: 5, #tileSeed: 225, #colGlows: [0, 0], #size: point({room.width + 24}, {room.height + 8}), #extraTiles: [12, 3, 12, 5], #light: 1]");

		project.Append("[#cameras: [");
		for (int i = 0; i < room.data.cameras.Count; i++) {
			if (i > 0) project.Append(", ");
			RoomData.Camera c = room.data.cameras[i];
			project.Append($"point({c.position.x + 240.0f:F1}, {c.position.y + 60.0f:F1})"); // 240 = 12 * 20, 60 = 3 * 20 (the additional tile borders * 20)
		}
		project.Append("], #selectedCamera: 0, #quads: [");

		for (int i = 0; i < room.data.cameras.Count; i++) {
			if (i > 0) project.Append(", ");
			RoomData.Camera c = room.data.cameras[i];

			static string AngLen(Vector2 a) {
				return $"[{Math.Atan2(a.x, a.y) * (180.0 / Math.PI):F4}, {a.Length:F4}]";
			}

			project.Append($"[{AngLen(c.angles[0])}, {AngLen(c.angles[1])}, {AngLen(c.angles[2])}, {AngLen(c.angles[3])}]");
		}
		project.AppendLine("], #Keys: [#n: 0, #d: 0, #e: 0, #p: 0], #lastKeys: [#n: 0, #d: 0, #e: 0, #p: 0]]");

		project.AppendLine($"[#waterLevel: {room.data.waterHeight}, #waterInFront: {(room.data.waterInFront ? "1" : "0")}, #waveLength: 60, #waveAmplitude: 5, #waveSpeed: 10]");
		project.AppendLine("[#props: [], #lastKeys: [#w: 0, #a: 0, #s: 0, #d: 0, #L: 0, #n: 0, #m1: 0, #m2: 0, #c: 0, #z: 0], #Keys: [#w: 0, #a: 0, #s: 0, #d: 0, #L: 0, #n: 0, #m1: 0, #m2: 0, #c: 0, #z: 0], #workLayer: 1, #lstMsPs: point(0, 0), #pmPos: point(1, 1), #pmSavPosL: [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1], #propRotation: 0, #propStretchX: 1, #propStretchY: 1, #propFlipX: 1, #propFlipY: 1, #depth: 0, #color: 0]");

		File.WriteAllText(filePath, project.ToString());
	}

	public static bool Render(Room room, out string errorMessage) {
		bool success = true;
		errorMessage = "";
		string updateBaseText = "";
		if (WorldWindow.renderStatusPopup != null) {
			updateBaseText = WorldWindow.renderStatusPopup.GetText();
		}

		if (room.data.cameras.Count <= 0) {
			errorMessage += "No cameras in room!\n";
			success = false;
		}
		List<(string imageID, byte[] image)> renderedImages = [];
		for (int i = 0; i < room.data.cameras.Count; i++) {
			if (WorldWindow.renderStatusPopup != null) WorldWindow.renderStatusPopup?.UpdateText(updateBaseText + " " + (i + 1) + "/" + room.data.cameras.Count);
			try {
				renderedImages.Add(new ($"_{i + 1}", RenderCamera(room, room.data.cameras[i])));
			}
			catch (Exception e) {
				success = false;
				errorMessage += $"{e.Message}\n";
				break;
			}
		}
		if (Settings.UpdateRoomImagesOnExport)
			room.renderedImages = [.. renderedImages];
		else {
			Logger.Info($"saving rendered images for room {room.name}");
			foreach ((string imageID, byte[] image) in room.renderedImages) {
				try {
					string imageOutputPath = Path.Combine("renderOutput", WorldWindow.region.acronym, $"{WorldExporter.GetFileName(room.name)}{imageID}.png");
					Logger.Info($"    saving {imageOutputPath}");
					using Stream stream = File.OpenWrite(imageOutputPath);
					ImageWriter writer = new ImageWriter();
					writer.WritePng(image, Main.CameraTextureWidth, Main.CameraTextureHeight, ColorComponents.RedGreenBlue, stream);
				}
				catch (Exception ex) {
					Logger.Error("Exporting screen failed: " + ex.Message);
				}
			}
			room.renderedImages = [];
		}
		return success;
	}

	// NOTE - Shortcut dots don't seem to line up properly - this may be a result of cangles
	private static byte[] RenderCamera(Room room, RoomData.Camera camera) {
		byte[] image = new byte[Main.CameraTextureWidth * Main.CameraTextureHeight * 3];

		for(int i = 0; i < image.Length; i++) {
			image[i] = 255;
		}

		int firstTilePositionX = Mathf.FloorToInt(camera.position.x / 20) - 1;
		int firstTilePositionY = Mathf.FloorToInt(camera.position.y / 20) - 1;
		int lastTilePositionX = Mathf.CeilToInt((camera.position.x + Main.CameraTextureWidth) / 20);
		int lastTilePositionY = Mathf.CeilToInt((camera.position.y + Main.CameraTextureHeight) / 20);

		for(int y = firstTilePositionY; y <= lastTilePositionY; y++) {
			for(int x = firstTilePositionX; x <= lastTilePositionX; x++) {
				uint tileType = room.GetTile(x, y, true);
				float offsetX = camera.position.x;
				float offsetY = camera.position.y;
				int pixelOffsetX = Mathf.FloorToInt(offsetX);
				int pixelOffsetY = Mathf.FloorToInt(offsetY);

				if ((tileType % 16) == 1) {
					for (int tileY = 0; tileY < 20; tileY++) {
						int pixelYPos = y * 20 - pixelOffsetY + tileY;
						for (int tileX = 0; tileX < 20; tileX++) {
							int pixelXPos = x * 20 - pixelOffsetX + tileX;

							if (pixelXPos >= 0 && pixelXPos < Main.CameraTextureWidth && pixelYPos >= 0 && pixelYPos < Main.CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * Main.CameraTextureWidth) * 3;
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

							if (pixelXPos >= 0 && pixelXPos < Main.CameraTextureWidth && pixelYPos >= 0 && pixelYPos < Main.CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * Main.CameraTextureWidth) * 3;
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

							if (pixelXPos >= 0 && pixelXPos < Main.CameraTextureWidth && pixelYPos >= 0 && pixelYPos < Main.CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * Main.CameraTextureWidth) * 3;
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
							if (pixelXPos >= 0 && pixelXPos < Main.CameraTextureWidth && pixelYPos >= 0 && pixelYPos < Main.CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * Main.CameraTextureWidth) * 3;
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

							if (pixelXPos >= 0 && pixelXPos < Main.CameraTextureWidth && pixelYPos >= 0 && pixelYPos < Main.CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * Main.CameraTextureWidth) * 3;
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

							if (pixelXPos >= 0 && pixelXPos < Main.CameraTextureWidth && pixelYPos >= 0 && pixelYPos < Main.CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * Main.CameraTextureWidth) * 3;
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

							if (pixelXPos >= 0 && pixelXPos < Main.CameraTextureWidth && pixelYPos >= 0 && pixelYPos < Main.CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * Main.CameraTextureWidth) * 3;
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

							if (pixelXPos >= 0 && pixelXPos < Main.CameraTextureWidth && pixelYPos >= 0 && pixelYPos < Main.CameraTextureHeight) {
								int index = (pixelXPos + pixelYPos * Main.CameraTextureWidth) * 3;
								SetPixel(image, index, 95, 0, 0);
							}
						}
					}
				}
			}
		}
		return image;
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

	public static List<Vector2i> Line(int x0, int y0, int x1, int y1, bool connected = false) {
		List<Vector2i> points = [];

		int dx = Math.Abs(x1 - x0);
		int dy = Math.Abs(y1 - y0);
		int sx = (x0 < x1) ? 1 : -1;
		int sy = (y0 < y1) ? 1 : -1;
		int error = dx - dy;

		while (true) {
			points.Add(new Vector2i(x0, y0));

			if (x0 == x1 && y0 == y1)
				break;

			int e2 = 2 * error;
			if (e2 > -dy) {
				error -= dy;
				x0 += sx;
			}
			if (!(connected && (e2 > -dy)) && e2 < dx) {
				error += dx;
				y0 += sy;
			}
		}

		return points;
	}
}