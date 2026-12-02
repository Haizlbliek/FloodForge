using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FloodForge.Popups;
using Stride.Core;
using Stride.Core.Extensions;

namespace FloodForge.World;

// REVIEW: Make sure to load correctly capitalized room name

public static class WorldParser {
	private static readonly List<(string, Dictionary<string, RoomAttractiveness>)> roomAttractiveness = [];

	public static RoomAttractiveness ParseRoomAttractiveness(string value) {
		return value switch {
			"neutral" => RoomAttractiveness.Neutral,
			"forbidden" => RoomAttractiveness.Forbidden,
			"avoid" => RoomAttractiveness.Avoid,
			"like" => RoomAttractiveness.Like,
			"stay" => RoomAttractiveness.Stay,
			_ => RoomAttractiveness.Default
		};
	}

	public static void ParseProperties(string path) {
		foreach (string line in File.ReadAllLines(path)) {
			if (line.IsNullOrEmpty()) continue;

			if (line.StartsWith("Subregion: ")) {
				string subregionName = line[(line.IndexOf(':') + 2)..];
				Logger.Info("Subregion: " + subregionName);
				WorldWindow.region.subregions.Add(subregionName);
			}
			else if (line.StartsWith("Room_Attr: ")) {
				string attr = line[(line.IndexOf(':') + 2)..];
				string room = attr[0..attr.IndexOf(':')];
				string[] states = attr[(attr.IndexOf(':') + 2)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				Dictionary<string, RoomAttractiveness> attractiveness = [];
				foreach (string state in states) {
					int idx = state.IndexOf('-');
					string creature = state[..idx];
					string value = state[(idx+1)..];
					creature = Mods.ParseCreature(creature);
					attractiveness[creature] = ParseRoomAttractiveness(value.ToLowerInvariant());
				}
				if (room.Equals("default", StringComparison.InvariantCultureIgnoreCase)) {
					WorldWindow.region.defaultAttractiveness = attractiveness;
				}
				else
					roomAttractiveness.Add((room, attractiveness));
			}
			else if (line.StartsWith("//FloodForge|")) {
				string[] splits = line.Split('|');
				try {
					if (splits[1] == "SubregionColorOverride") {
						WorldWindow.region.overrideSubregionColors[int.Parse(splits[2])] = Color.Parse(splits[3]);
					}
				} catch (Exception ex) {
					Logger.Warn("Error while loading property comment: " + ex);
				}
			}
			else {
				WorldWindow.region.extraProperties += line + "\n";
			}
		}
	}

	public static bool ParseMapRoom(string line, out MapDraggable? offsetDraggable, string? timeline) {
		offsetDraggable = null;
		string? roomName = line[..line.IndexOf(':')];

		Room? room = WorldWindow.region.rooms.FirstOrDefault(x => x.name.Equals(roomName, StringComparison.InvariantCultureIgnoreCase));
		
		if (roomName.StartsWith("offscreenden", StringComparison.InvariantCultureIgnoreCase)) {
			room = WorldWindow.region.rooms.FirstOrDefault(x => x is OffscreenRoom);
		}

		if (room == null) {
			Logger.Warn($"MapRoom {roomName} not found!");
			return true;
		}

		Room dataTarget = room;
		MapDraggable positionTarget = room;
		Room sizeSource = room;
		if (timeline != null) {
			ReplaceRoom? relevantReplaceRoom = room.replaceRooms.LastOrDefault(x => x.condition.timeline.OverlapsWith(timeline));
			if (relevantReplaceRoom != null) {
				dataTarget = relevantReplaceRoom.replacedRoom;
				positionTarget = relevantReplaceRoom;
				sizeSource = relevantReplaceRoom.replacingRoom;
				relevantReplaceRoom.hasHadPositionSet = true;
			}
		}
		
		string[] data = [.. line[(line.IndexOf(':') + 1)..].Split('>').Select(x => x.Replace("<", "").Trim())];
		float canonX = float.Parse(data[0]) / 3f;
		float canonY = float.Parse(data[1]) / 3f;
		float devX = float.Parse(data[2]) / 2f;
		float devY = float.Parse(data[3]) / 2f;
		int layer = data[4].IsNullOrEmpty() ? 0 : int.Parse(data[4]);
		string subregion = data[5];

		if (positionTarget.CanonPosition != Vector2.Zero) {
			totalAvgOffset = (totalAvgOffset * avgCount + (new Vector2(canonX - sizeSource.width * 0.5f, canonY + sizeSource.height * 0.5f) - positionTarget.CanonPosition)) / (avgCount + 1);
			avgCount++;
			return true;
		}
		offsetDraggable = positionTarget;

		positionTarget.CanonPosition.x = canonX - sizeSource.width * 0.5f;
		positionTarget.CanonPosition.y = canonY + sizeSource.height * 0.5f;
		positionTarget.DevPosition.x = devX;
		positionTarget.DevPosition.y = devY + sizeSource.height;

		if (gridOffsets.FirstOrDefault(x => x.Item1 == room).Item1 == null)
			gridOffsets.Add((room, new (Mathf.Mod1(positionTarget.CanonPosition.x), Mathf.Mod1(positionTarget.CanonPosition.y))));

		dataTarget.data.layer = layer;
		if (subregion.IsNullOrEmpty()) {
			dataTarget.data.subregion = -1;
		}
		else {
			int idx = WorldWindow.region.subregions.IndexOf(subregion);
			if (idx != -1) {
				dataTarget.data.subregion = idx;
			}
			else {
				dataTarget.data.subregion = WorldWindow.region.subregions.Count;
				WorldWindow.region.subregions.Add(subregion);
			}
		}

		return true;
	}

	// REVIEW - improve offset calculation robustness (and/or find out why it happens in the first place)
	// (it probably happens because of differing map sizes or differing map bounds, therefore different map origins... hmm)
	private static Vector2 totalAvgOffset;
	private static int avgCount;
	
	private static List<(Room, Vector2)> gridOffsets = [];
	public static bool ParseMap(string path) {
		gridOffsets = [];

		Dictionary<string, (int hidden, bool warpable, bool merge)> extraRoomData = new Dictionary<string, (int hidden, bool warpable, bool merge)>(StringComparer.InvariantCultureIgnoreCase);
		List<(string? timeline, string mapPath)> allMaps = [(null, path)];
		
		Logger.Info("Looking for alternate maps");
		string cutMapPath = path[..path.IndexOfReverse('.')];
		foreach (string alternatePath in Directory.GetFiles(WorldWindow.region.importFolderPath)) {
			if (alternatePath.StartsWith(cutMapPath, StringComparison.InvariantCultureIgnoreCase) && alternatePath.EndsWith(".txt", StringComparison.InvariantCultureIgnoreCase) && alternatePath != path) {
				string fileName = Path.GetFileNameWithoutExtension(alternatePath);
				Logger.Info($"found alternate map: {fileName}");
				string timeline = fileName.Split('-').Last();
				allMaps.Add((timeline, alternatePath));
			}
		}

		foreach ((string? timeline, string mapPath) in allMaps) {
			totalAvgOffset = Vector2.Zero;
			avgCount = 0;
			List<MapDraggable> offsetDraggables = [];
			foreach (string line in File.ReadAllLines(mapPath)) {
				if (line.IsNullOrEmpty()) continue;

				if (line.StartsWith("//FloodForge;")) {
					string[] data = line[(line.IndexOf(';') + 1)..].Split('|');
					if (data[0] == "ROOM") {
						(int hidden, bool warpable, bool merge) extra = (0, true, true);

						for (int i = 2; i < data.Length; i++) {
							string key = data[i];
							if (key.StartsWith("hidden=") && int.TryParse(key[7..], out extra.hidden)) {
							}
							else if (key == "hidden") {
								extra.hidden = 2;
							}
							else if (key == "nomerge") {
								extra.merge = false;
							}
							else if (key == "nowarp") {
								extra.warpable = false;
							}
						}
		
						extraRoomData[data[1]] = extra;
					}
				}
				else if (line.StartsWith("//")) {
					WorldWindow.region.extraMap += line + "\n";
				}
				else if (line.StartsWith("Connection: ")) {
					// LATER
				}
				else if (line.StartsWith("SpawnMigrationStream: ") || line.StartsWith("SpawnMigrationStreamMidpoint: ") || line.StartsWith("Def_Mat: ") || line.StartsWith("R: ") || line.StartsWith("[REFERENCE]") || line.StartsWith("I: ") || line.StartsWith("[IMAGE]")) {
					WorldWindow.region.extraMap += line + "\n";
					// LATER
				}
				else {
					try {
						if (!ParseMapRoom(line, out MapDraggable? affectedOffsetDraggable, timeline)) {
							return false;
						}
						if (affectedOffsetDraggable != null)
							offsetDraggables.Add(affectedOffsetDraggable);
					}
					catch (Exception e) {
						Logger.Warn($"Issue encountered while parsing {Path.GetFileName(mapPath)}");
						Logger.Warn($"> {line}");
						Logger.Warn(e);
					}
				}
			}
			if (offsetDraggables.Count != 0 && avgCount != 0 && totalAvgOffset != Vector2.Zero) {
				Logger.Info($"map offset detected in map {Path.GetFileNameWithoutExtension(mapPath)}, fixing");
				Logger.Info($"offsetDraggables.Count: {offsetDraggables.Count}; avg offset: ({totalAvgOffset.x};{totalAvgOffset.y})");
				foreach (MapDraggable offsetDraggable in offsetDraggables) {
					offsetDraggable.CanonPosition -= totalAvgOffset;
				}
			}
		}

		foreach (ReplaceRoom replaceRoom in WorldWindow.replaceRooms) {
			if (!replaceRoom.hasHadPositionSet) {
				replaceRoom.CanonPosition = replaceRoom.replacedRoom.CanonPosition;
				replaceRoom.DevPosition = replaceRoom.replacedRoom.DevPosition;
				replaceRoom.hasHadPositionSet = true;
			}
		}

		foreach (KeyValuePair<string, (int hidden, bool warpable, bool merge)> pair in extraRoomData) {
			Room room = WorldWindow.region.rooms.First(x => x.name.Equals(pair.Key, StringComparison.InvariantCultureIgnoreCase));

			room.data.hidden = pair.Value.hidden;
			room.data.warpable = pair.Value.warpable;
			room.data.merge = pair.Value.merge;
		}

		if (gridOffsets.Count != 0) {
			List<(float, int)> xOffsetCounters = [];
			List<(float, int)> yOffsetCounters = [];
			foreach ((Room room, Vector2 offset) in gridOffsets) {
				bool found = false;
				for (int i = 0; i < xOffsetCounters.Count; i++) {
					(float existingXOffset, int count) = xOffsetCounters[i];
					if (Math.Round(existingXOffset, 4) == Math.Round(offset.x, 4)) {
						xOffsetCounters[i] = (offset.x, count + 1);
						found = true;
						break;
					}
				}
				if (!found)
					xOffsetCounters.Add((offset.x, 1));
				found = false;
				for (int i = 0; i < yOffsetCounters.Count; i++) {
					(float existingYOffset, int count) = yOffsetCounters[i];
					if (Math.Round(existingYOffset, 4) == Math.Round(offset.y, 4)) {
						yOffsetCounters[i] = (offset.y, count + 1);
						found = true;
						break;
					}
				}
				if (!found)
					yOffsetCounters.Add((offset.y, 1));
			}
			List<(float, int)> orderedXOffsetCounters = [.. xOffsetCounters.OrderByDescending(x => x.Item2)];
			List<(float, int)> orderedYOffsetCounters = [.. yOffsetCounters.OrderByDescending(x => x.Item2)];
			Vector2 commonDir = new(orderedXOffsetCounters.First().Item1, orderedYOffsetCounters.First().Item1);
			if (commonDir != Vector2.Zero) {
				Vector2 reverseOffset = -commonDir;
				foreach (Room room in WorldWindow.region.rooms) {
					room.CanonPosition += reverseOffset;
					room.DevPosition += reverseOffset;
					foreach (ReplaceRoom replaceRoom in room.replaceRooms) {
						replaceRoom.CanonPosition += reverseOffset;
						replaceRoom.DevPosition += reverseOffset;
					}
				}
			}
		}

		return true;
	}

	private enum WorldParseState {
		None,
		ConditionalLinks,
		Rooms,
		Creatures,
		BatMigrationBlockages,
	}

	private struct ConnectionToAdd {
		public Room roomA;
		public uint roomAExitID;
		public Room? roomB = null;
		public string roomBName = "";
		public uint? roomBExitID = null;

		public ConnectionToAdd(Room roomA, uint connectionA, string roomBName) {
			this.roomA = roomA;
			this.roomAExitID = connectionA;
			this.roomBName = roomBName;
		}
	}

	private struct ConditionalConnection {
		public string originLine = ""; // this is only there for debug purposes
		public Room roomA;
		public uint roomAExitID;
		public Room? roomB = null;
		public string roomBName = "";
		public uint? roomBExitID = null;
		public Timeline timeline = new();
		public string[] preProcessorConditions = [];

		public ConditionalConnection(Room roomA, uint connectionA, string roomBName, string originLine = "") {
			this.roomA = roomA;
			this.roomAExitID = connectionA;
			this.roomBName = roomBName;
			this.originLine = originLine;
		}
	}

	private static Room CreateRoom(string name) {
		Room returnValue;
		if (name.StartsWith("offscreenden", StringComparison.InvariantCultureIgnoreCase)) {
			returnValue = new OffscreenRoom(name, name);
		}
		else {
			string path = WorldWindow.region.importRoomsPath;
			if (name.StartsWith("gate", StringComparison.InvariantCultureIgnoreCase)) {
				string parentPath = PathUtil.Parent(path);
				path = PathUtil.FindDirectory(parentPath, "gates") ?? "";
				if (path.IsNullOrEmpty()) {
					Logger.Warn($"Couldn't find gates folder in {parentPath}");
				}
			}

			string pathName = WorldWindow.region.roomFilesLowerCase == null ? name : ((bool)WorldWindow.region.roomFilesLowerCase ? name.ToLowerInvariant() : name.ToUpperInvariant());
			string filePath = PathUtil.FindFile(path, pathName + ".txt", true) ?? "";
			if (filePath.IsNullOrEmpty()) {
				string casing = name.Equals(name.ToUpperInvariant()) ? "upper" : (name.Equals(name.ToLowerInvariant()) ? "lower" : "unknown");
				filePath = PathUtil.FindFile(path, name + ".txt") ?? "";
				if (filePath.IsNullOrEmpty())
					Logger.Warn("Unable to find non-sensitive room");
				else {
					string fileName = Path.GetFileNameWithoutExtension(filePath);
					string fileCasing = fileName.Equals(fileName.ToUpperInvariant()) ? "upper" : (fileName.Equals(fileName.ToLowerInvariant()) ? "lower" : "unknown");
					if (fileCasing.Equals(casing, StringComparison.InvariantCultureIgnoreCase)) {
						if (!casing.Equals("unknown")) {
							WorldWindow.region.roomFilesLowerCase = casing.Equals("lower");
							Logger.Warn($"set roomFilesLowerCase to {WorldWindow.region.roomFilesLowerCase}");
						}
					}
					else if (!fileCasing.Equals("unknown")) {
						WorldWindow.region.roomFilesLowerCase = fileCasing.Equals("lower");
						Logger.Warn($"set roomFilesLowerCase to {WorldWindow.region.roomFilesLowerCase}");
					}
				}
			}
			if (filePath.IsNullOrEmpty()) {
				Logger.Warn($"Room file {path}/{pathName}.txt could not be found");
			}

			returnValue = new Room(filePath, name);
		}
		return returnValue;
	}

	private static void ParseWorldRoom(string line, ref List<ConnectionToAdd> connectionsToAdd) {
		LogParser($"Checking line {line}");
		string[] data = line.Split(':', StringSplitOptions.TrimEntries);
		if (data.Length < 2) return;

		string roomName = data[0];
		string[] connections = data[1].Split(',', StringSplitOptions.TrimEntries);
		string[] tags = data[2..];

		PreProcessors? preProcessors = null;

		if (roomName[0] == '{') {
			int closingBracketPosition = roomName.IndexOf('}');
			string conditions = roomName[1..closingBracketPosition];
			roomName = roomName[(closingBracketPosition + 1)..].Trim();
			preProcessors = new(conditions.Split(','));
		}
		string roomAcronym = roomName.Split('_')[0];
		if (roomAcronym.Equals(WorldWindow.region.acronym, StringComparison.InvariantCultureIgnoreCase)) {
			roomName = WorldWindow.region.acronym + roomName[roomAcronym.Length..];
		}
		// if (WorldWindow.region.worldFileLowerCase == null && roomAcronym.Equals(WorldWindow.region.acronym, StringComparison.InvariantCultureIgnoreCase)) {
		// 	if (!WorldWindow.region.acronym.ToLowerInvariant().Equals(WorldWindow.region.acronym.ToUpperInvariant())) {
		// 		if (roomAcronym.Equals(WorldWindow.region.acronym.ToLowerInvariant()))
		// 			WorldWindow.region.worldFileLowerCase = true;
		// 		else if (roomAcronym.Equals(WorldWindow.region.acronym.ToUpperInvariant()))
		// 			WorldWindow.region.worldFileLowerCase = false;
		// 	}
		// }

		Room? room = WorldWindow.region.rooms.FirstOrDefault(x => x.name.Equals(roomName, StringComparison.InvariantCultureIgnoreCase));
		if (room == null) {
			room = CreateRoom(roomName);
			WorldWindow.region.rooms.Add(room);
		}

		if (preProcessors != null)
			room.conditional.conditions.Add(new(preProcessors, Timeline.All));

		uint connectionId = 0;
		for (int j = 0; j < connections.Length; j++) {
			string connection = connections[j];
			LogParser($"connections[{j}] - {connection}");
			if (connection.IsNullOrEmpty()) {
				continue;
			}
			if (connection.Equals("disconnected", StringComparison.InvariantCultureIgnoreCase)) {
				connectionId++;
				continue;
			}

			int openArrow = connection.IndexOf('<');
			int closeArrow = connection.IndexOf('>');
			int foundIndex = -1;
			if (openArrow != -1 && closeArrow != -1) {
				if (int.TryParse(connection[(openArrow + 1)..closeArrow], out int outcome)) {
					if (!WorldWindow.connectionExtensionsEnabled) {
						// REVIEW - add popup to allow user to decide?
						WorldWindow.connectionExtensionsEnabled = true;
						Logger.Info($"ConnectionExtensions syntax detected in room {room.name}, set to enabled");
					}
					foundIndex = outcome;
					connection = connection[..openArrow];
				}
				else {
					Logger.Info($"Failed to parse connection {connection} index ({connection[(openArrow + 1)..closeArrow]}) to int");
				}
			}
			LogParser($"foundIndex: - {foundIndex}; connection: {connection}");

			if (connection.Equals(roomName, StringComparison.InvariantCultureIgnoreCase) && foundIndex == -1 || foundIndex == j) {
				connectionsToAdd.Add(new ConnectionToAdd() {
					roomA = room,
					roomAExitID = (uint)j,
					roomB = room,
					roomBExitID = (uint)j,
					roomBName = roomName
				});
			}

			bool alreadyExists = false;
			for (int i = 0; i < connectionsToAdd.Count; i++) { // look through the connections that have already been found
				ConnectionToAdd connectionData = connectionsToAdd[i];
				if (connectionData.roomB != null && !(connectionData.roomB == room)) continue; // if a connection has already found its other side, skip that connection
				// otherwise, check if the found connection: - comes from the room we're looking for, and: - is looking for this room

				if (connectionData.roomA.name.Equals(connection, StringComparison.InvariantCultureIgnoreCase) && connectionData.roomBName.Equals(roomName, StringComparison.InvariantCultureIgnoreCase)) {
					if (WorldWindow.connectionExtensionsEnabled) {
						if (connectionData.roomBExitID != null && connectionData.roomBExitID != connectionId)
							continue;
					}
					connectionsToAdd[i] = connectionData with { roomB = room, roomBExitID = connectionId };
					alreadyExists = true;
					if (foundIndex != -1)
						break;
				}
			}

			if (alreadyExists) {
				connectionId++;
				continue;
			}

			ConnectionToAdd connectionToAdd = new ConnectionToAdd(room, connectionId, connection);
			if (foundIndex != -1)
				connectionToAdd.roomBExitID = (uint)foundIndex;
			connectionsToAdd.Add(connectionToAdd);
			connectionId++;
		}

		room.data.tags = [ ];
		tags.ForEach(t => { room.data.tags.Toggle(t); Mods.roomTagNames.TryAdd(t, t); });
	}

	// TODO: Handle dynamically
	private static DenCreature.Tag ParseCreatureTag(string tag, string type) {
		if (tag.StartsWith("Mean")) {
			return new DenCreature.FloatTag(Mods.tags["mean"], float.Parse(tag[(tag.IndexOf(':') + 1)..], NumberStyles.Any, CultureInfo.InvariantCulture));
		}
		else if (tag.StartsWith("Seed")) {
			return new DenCreature.IntegerTag(Mods.tags["seed"], int.Parse(tag[(tag.IndexOf(':') + 1)..], NumberStyles.Any, CultureInfo.InvariantCulture));
		}
		else if (tag.StartsWith("RotType")) {
			return new DenCreature.IntegerTag(Mods.tags["rottype"], int.Parse(tag[(tag.IndexOf(':') + 1)..], NumberStyles.Any, CultureInfo.InvariantCulture));
		}

		if (!tag.Contains(':')) {
			try {
				if (type == "polemimic") {
					return new DenCreature.IntegerTag(Mods.tags["polemimic_length"], int.Parse(tag[(tag.IndexOf(':') + 1)..], NumberStyles.Any, CultureInfo.InvariantCulture));
				}
				else {
					return new DenCreature.FloatTag(Mods.tags["centipede_length"], float.Parse(tag[(tag.IndexOf(':') + 1)..], NumberStyles.Any, CultureInfo.InvariantCulture));
				}
			}
			catch (FormatException) {}
		}

		return new DenCreature.Tag(Mods.GetOrCreateTag(tag));
	}

	private static bool ParseWorldCreatureLineage(string[] splits, Room room, Timeline timeline, string[] preProcessorConditions) {
		int denId = int.Parse(splits[2]);

		if (room is OffscreenRoom offscreenRoom) {
			denId = 0;
			offscreenRoom.GetDen();
		}

		if (!room.HasDen(denId)) {
			Logger.Warn($"{room.name} missing den {denId}");
			return false;
		}

		Den den = room.GetDen(denId);
		DenLineage lineage = new DenLineage("", 0) {
			condition = new(new(preProcessorConditions), timeline)
		};
		den.creatures.Add(lineage);

		DenCreature creature = lineage;
		bool first = true;
		foreach (string creatureInDen in Regex.Split(splits[3], @",(?![^{]*})").Select(s => s.Trim())) {
			if (!first) {
				creature.lineageTo = new DenCreature("", 0);
				creature = creature.lineageTo;
			}
			first = false;

			string[] sections = Regex.Split(creatureInDen, @"-(?![^{]*})");
			creature.type = Mods.ParseCreature(sections[0]);
			creature.count = 1;

			for (int i = 1; i < sections.Length; i++) {
				string section = sections[i];

				if (section[0] != '{') {
					creature.lineageChance = float.Parse(section);
					continue;
				}

				section = section[1..^1];
				string[] tags = section.Split(',', '|');
				foreach (string tagStr in tags) {
					creature.AddTag(ParseCreatureTag(tagStr, creature.type));
				}
			}
		}

		return true;
	}

	private static bool ParseWorldCreatureNormal(string[] splits, Room room, Timeline timeline, string[] preProcessorConditions) {
		foreach (string creatureInDen in Regex.Split(splits[1], @",(?![^{]*})").Select(s => s.Trim())) {
			string[] sections = Regex.Split(creatureInDen, @"-(?![^{]*})");
			int denId = int.Parse(sections[0], NumberStyles.Any, CultureInfo.InvariantCulture);
			string creature = sections[1];
			string parsedCreature = Mods.ParseCreature(creature);

			if (room is OffscreenRoom offscreenDen) {
				denId = 0;
				offscreenDen.GetDen();
			}

			bool addGarbageWormAnyway = false;
			if (parsedCreature.Equals("GarbageWorm", StringComparison.InvariantCultureIgnoreCase)) {
				if (!room.hasGarbageWormHoles || (!room.HasDen(denId))) {
					if (room.hasGarbageWormHoles) {
						Logger.Warn($"Invalid garbage worm detected within {room.name}!\nCreature: {parsedCreature}; expected {room.GarbageWormHoleIndex}, got {denId}\n > {creatureInDen}");
						WorldWindow.invalidCreatures.Add($"{room.name}: {creatureInDen} - invalid garbage worm index");
						addGarbageWormAnyway = true;
					}
					else {
						Logger.Warn($"Invalid garbage worm detected within {room.name}!\nRoom has no garbage worm holes");
						WorldWindow.invalidCreatures.Add($"{room.name}: {creatureInDen} - room has no garbage worm holes");
					}
				}
			}

			if (denId == room.GarbageWormHoleIndex || addGarbageWormAnyway) {
				GarbageWormDen worm = new GarbageWormDen() {
					isInvalidGarbageWormDen = addGarbageWormAnyway,
					type = parsedCreature,
					timeline = timeline,
					preProcessorConditions = preProcessorConditions,
					count = sections.Length < 3 ? 1 : int.Parse(sections[2])
				};
				room.garbageWormDens.Add(worm);
				continue;
			}

			if (!room.HasDen(denId)) {
				Logger.Warn($"{room.name} missing den {denId}");
				WorldWindow.invalidCreatures.Add($"{room.name}: {creatureInDen} - missing den {denId}");
				return false;
			}

			Den den = room.GetDen(denId);
			DenLineage lineage = new DenLineage(parsedCreature, 1) {
				condition = new(new(preProcessorConditions), timeline)
			};
			den.creatures.Add(lineage);

			for (int i = 2; i < sections.Length; i++) {
				string section = sections[i];

				if (section[0] != '{') {
					lineage.count = int.Parse(section);
					continue;
				}

				section = section[1..^1];
				string[] tags = section.Split(',', '|');
				foreach (string tagStr in tags) {
					lineage.AddTag(ParseCreatureTag(tagStr, lineage.type));
				}
			}
		}

		return true;
	}

	private static bool ParseWorldCreature(string line) {
		try {
			string[] splits = line.Split(" : ", StringSplitOptions.TrimEntries);
			Timeline timeline = new();
			string[] preProcessorConditions = [];

			if (splits[0][0] == '(') {
				int closingBracketPosition = splits[0].IndexOf(')');
				string v = splits[0][1..closingBracketPosition];
				splits[0] = splits[0][(closingBracketPosition + 1)..].Trim();
				if (v.StartsWith("x-", StringComparison.InvariantCultureIgnoreCase)) {
					timeline.timelineType = TimelineType.Except;
					v = v[2..];
				}
				else {
					timeline.timelineType = TimelineType.Only;
				}
				timeline.timelines = [.. v.Split(',')];
			}
			if (splits[0][0] == '{') {
				int closingBracketPosition = splits[0].IndexOf('}');
				string conditions = splits[0][1..closingBracketPosition];
				splits[0] = splits[0][(closingBracketPosition + 1)..].Trim();
				preProcessorConditions = [.. conditions.Split(',')];
				preProcessorConditions.ForEach(c => Mods.preProcessorConditions.Add(c));
			}

			bool lineage = splits[0].Equals("lineage", StringComparison.InvariantCultureIgnoreCase);
			string roomName = lineage ? splits[1] : splits[0];
			Room? room = roomName.Equals("offscreen", StringComparison.InvariantCultureIgnoreCase)
				? WorldWindow.region.offscreenDen
				: WorldWindow.region.rooms.FirstOrDefault(x => x.name.Equals(roomName, StringComparison.InvariantCultureIgnoreCase));

			if (room == null) {
				Logger.Warn($"No room {roomName}({lineage}) for creature");
				return false;
			}

			if (lineage) {
				if (!ParseWorldCreatureLineage(splits, room, timeline, preProcessorConditions)) return false;
			}
			else {
				if (!ParseWorldCreatureNormal(splits, room, timeline, preProcessorConditions)) return false;
			}
		}
		catch (Exception e) {
			Logger.Warn(e);
			return false;
		}

		return true;
	}

	private static string[] SplitTopLevel(string item, char separator, char[] openers, char[] closers, StringSplitOptions options) {
		List<string> items = [];
		string currentItem = "";
		Stack<int> depth = [];
		for (int i = 0; i < item.Length; i++) {
			if (openers.Contains(item[i])) {
				depth.Push(openers.IndexOf(item[i]));
				currentItem += item[i];
			}
			else if (closers.Contains(item[i]) && depth.Count > 0 && closers[depth.Peek()] == item[i]) {
				depth.Pop();
				currentItem += item[i];
			}
			else {
				if (item[i] == separator && depth.Count == 0) {
					if (options == StringSplitOptions.TrimEntries) {
						currentItem = currentItem.Trim();
					}
					if (currentItem != "" || options != StringSplitOptions.RemoveEmptyEntries) {
						items.Add(currentItem);
					}
					currentItem = "";
				}
				else {
					currentItem += item[i];
				}
			}
		}
		if (currentItem != "") {
			if (options == StringSplitOptions.TrimEntries) {
				currentItem = currentItem.Trim();
			}
			items.Add(currentItem);
		}
		return [.. items];
	}

	// TODO - Add to settings
	private static bool enableLogParser = false;
	private static void LogParser(string message) {
		if (enableLogParser)
			Logger.Info(message);
	}

	private static bool ParseWorldConditionalLink(string link, ref List<ConditionalConnection> conditionalConnectionsToAdd) {
		string[] parts = SplitTopLevel(link, ':', ['(', '{'], [')', '}'], StringSplitOptions.TrimEntries);
		if (parts.Length < 3 || parts.Length > 4) {
			Logger.Warn("Skipping line due to improper length");
			Logger.Warn($"> {link}");
			return false;
		}

		string[] preProcessorConditions = [];

		if (parts[0].Length == 0) {
			Logger.Warn($"Skipping line due to invalid conditional/timeline");
			Logger.Warn($"> {link}");
			return false;
		}
		if (parts[0][0] == '{') {
			int closingBracketPosition = parts[0].IndexOf('}');
			string conditions = parts[0][1..closingBracketPosition];
			parts[0] = parts[0][(closingBracketPosition + 1)..].Trim();
			preProcessorConditions = [.. conditions.Split(',')];
			preProcessorConditions.ForEach(s => Mods.preProcessorConditions.Add(s)); // TODO - extend this to connections, replacerooms & creatures
		}

		bool xminus = parts[0].StartsWith("x-", StringComparison.InvariantCultureIgnoreCase);
		if (xminus)
			parts[0] = parts[0][2..];
		string[] timelines = parts[0].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		Timeline timeline = new(TimelineType.Only, [.. timelines]);

		string mod = parts[1].ToLowerInvariant();

		if (parts.Length == 3) {
			string roomName2 = parts[2];
			Room? room2 = WorldWindow.region.rooms.FirstOrDefault(x => x.name.Equals(roomName2, StringComparison.InvariantCultureIgnoreCase));
			if (room2 == null) {
				Logger.Warn($"Skipping line due to missing room {roomName2}");
				Logger.Warn($"> {link}");
				return false;
			}

			room2.conditional.conditions.Add(new(new(preProcessorConditions), new(mod == "exclusiveroom" ^ xminus ? TimelineType.Only : TimelineType.Except, [.. timelines])));
			return true;
		}
		else if (parts.Length == 4 && mod == "replaceroom") {
			LogParser($"Parsing REPLACEROOM: {link}");
			ReplaceRoom? similarReplaceRoom = WorldWindow.replaceRooms.FirstOrDefault(x => x.replacedRoom.name.Equals(parts[2], StringComparison.InvariantCultureIgnoreCase) && x.replacingRoom.name.Equals(parts[3], StringComparison.InvariantCultureIgnoreCase) && x.condition.preProcessors.items.Count == 0 && preProcessorConditions.Length == 0 && !((x.condition.timeline.timelineType == TimelineType.Except) ^ xminus));
			if (similarReplaceRoom != null) {
				LogParser($"Existing replaceRoom found matching parameters.");
				foreach (string timelineEntry in timelines) {
					similarReplaceRoom.condition.timeline.timelines.Add(timelineEntry);
				}
			}
			else {
				Room? foundRoom = WorldWindow.region.rooms.FirstOrDefault(x => x.name.Equals(parts[2], StringComparison.InvariantCultureIgnoreCase));
				if (foundRoom != null) {
					LogParser($"Found room {foundRoom.name}!");
					Room? replacingRoom = WorldWindow.region.rooms.FirstOrDefault(x => x.name.Equals(parts[3], StringComparison.InvariantCultureIgnoreCase));
					replacingRoom ??= WorldWindow.replaceReferenceRooms.FirstOrDefault(x => x.name.Equals(parts[3], StringComparison.InvariantCultureIgnoreCase));
					if (replacingRoom == null) {
						replacingRoom = CreateRoom(parts[3]);
						replacingRoom.isVirtualRoom = true;
						WorldWindow.replaceReferenceRooms.Add(replacingRoom);
					}
					ReplaceRoom newReplaceRoom = new ReplaceRoom(replacingRoom, foundRoom, new(xminus ? TimelineType.Except : TimelineType.Only, [..timelines]), []);
					replacingRoom.referencingReplaceRooms.Add(newReplaceRoom);
					foundRoom.replaceRooms.Add(newReplaceRoom);
					WorldWindow.replaceRooms.Add(newReplaceRoom);
				}
				else {
					Logger.Warn($"No room {parts[2]} found!");
				}
			}
			return true;
		}

		LogParser($"LINK: {link}");
		LogParser($"isConnection");

		string roomName = parts[1];
		LogParser($"roomName: {roomName}");
		Room? room = WorldWindow.region.rooms.FirstOrDefault(x => x.name.Equals(roomName, StringComparison.InvariantCultureIgnoreCase));
		if (room == null) {
			Logger.Warn($"Skipping line due to missing room {roomName}");
			Logger.Warn($"> {link}");
			return false;
		}

		string currentConnection = parts[2];
		int currentConnectionId = -1;
		{
			int openArrow = currentConnection.IndexOf('<');
			int closeArrow = currentConnection.IndexOf('>');
			if (openArrow != -1 && closeArrow != -1) {
				if (int.TryParse(currentConnection[(openArrow + 1)..closeArrow], out int outcome)) {
					if (!WorldWindow.connectionExtensionsEnabled) {
						WorldWindow.connectionExtensionsEnabled = true;
						Logger.Info($"ConnectionExtensions syntax detected in link {link}, set to enabled");
					}
					currentConnectionId = outcome;
					currentConnection = currentConnection[..openArrow];
				}
				else {
					Logger.Error($"Failed to parse connection {currentConnection} index ({currentConnection[(openArrow + 1)..closeArrow]}) to int");
					return false;
				}
			}
		}
		int disconnectedId = -1;
		bool isOriginallyDisconnected = int.TryParse(currentConnection, NumberStyles.Any, CultureInfo.InvariantCulture, out disconnectedId);
		LogParser($"currentConnection: {currentConnection}({currentConnectionId}){(isOriginallyDisconnected ? " (Disconnected)" : "")}");

		string toConnection = parts[3];
		int toConnectionId = -1;
		{
			int openArrow = toConnection.IndexOf('<');
			int closeArrow = toConnection.IndexOf('>');
			if (openArrow != -1 && closeArrow != -1) {
				if (int.TryParse(toConnection[(openArrow + 1)..closeArrow], out int outcome)) {
					if (!WorldWindow.connectionExtensionsEnabled) {
						WorldWindow.connectionExtensionsEnabled = true;
						Logger.Info($"ConnectionExtensions syntax detected in link {link}, set to enabled");
					}
					toConnectionId = outcome;
					toConnection = toConnection[..openArrow];
				}
				else {
					Logger.Error($"Failed to parse connection {toConnection} index ({toConnection[(openArrow + 1)..closeArrow]}) to int");
					return false;
				}
			}
		}
		LogParser($"toConnection: {toConnection}({toConnectionId})");

		if (currentConnection.Equals(toConnection, StringComparison.InvariantCultureIgnoreCase) && (!WorldWindow.connectionExtensionsEnabled || currentConnectionId == toConnectionId)) {
			Logger.Warn("Skipping line due to no change");
			Logger.Warn($"> {link}");
			return false;
		}

		Connection? connection = room.connections.FirstOrDefault(otherConnection => {
			bool roomAMatches = otherConnection.roomA.name.Equals(currentConnection, StringComparison.InvariantCultureIgnoreCase) && (currentConnectionId == -1 || otherConnection.roomAExitID == currentConnectionId);
			bool roomBMatches = otherConnection.roomB.name.Equals(currentConnection, StringComparison.InvariantCultureIgnoreCase) && (currentConnectionId == -1 || otherConnection.roomBExitID == currentConnectionId);
			return roomAMatches || roomBMatches;
		});
		LogParser($"foundConnection: {connection?.roomA.name}<{connection?.roomAExitID}>-{connection?.roomB.name}<{connection?.roomBExitID}>");

		bool disconnects = toConnection.Equals("disconnected", StringComparison.InvariantCultureIgnoreCase);
		LogParser($"Disconnects: {disconnects}");
		if (disconnects)
			timeline.timelineType = TimelineType.Except;

		int originConnectionId = -1;
		if (isOriginallyDisconnected) {
			LogParser($"trying to infer originConnectionId through disconnection id"); // here lies the problem.
			string timelineEntry = timelines[0]; // LATER: Figure out what this does and clean up
			bool[] connected = new bool[room.roomExits.Count];
			LogParser($"creating connectedList");
			for (int index = 0; index < connected.Length; index++) {
				foreach (Connection connection2 in room.connections) {
					if (!connection2.conditional.ShowsOnMap())
						continue;
					if (connection2.roomAExitID != index && connection2.roomBExitID != index)
						continue;
					bool sideARelevant = connection2.roomA == room && connection2.roomAExitID == index;
					bool sideBRelevant = connection2.roomB == room && connection2.roomBExitID == index;
					if (!sideARelevant && !sideBRelevant)
						continue;
					connected[index] = true;
				}
			}
			LogParser($"final connectedList:");
			string finalList = "";
			connected.ForEach(b => finalList += (finalList == "" ? "" : ", ") + b);
			LogParser(finalList);

			for (int i = 0; i < connected.Length; i++) {
				if (connected[i]) continue;

				disconnectedId--;
				if (disconnectedId == 0) {
					originConnectionId = i;
					break;
				}
			}
			LogParser($"result: {originConnectionId}");
		}
		else {
			LogParser($"taking originConnectionId from existing connection");
			if (connection == null) {
				Logger.Warn("Link missing connection, adding new connection anyways");
				Logger.Warn($"> {link}");
			}
			else {
				bool originalConnectionIsRoomA = connection.roomB.name.Equals(currentConnection, StringComparison.InvariantCultureIgnoreCase) && (currentConnectionId == -1 || connection.roomBExitID == currentConnectionId);
				originConnectionId = (int)(originalConnectionIsRoomA ? connection.roomAExitID : connection.roomBExitID);
			}
		}
		LogParser($"final originConnectionId: {originConnectionId}");

		string relevantConnection = disconnects ? currentConnection : toConnection;
		int relevantConnectionId = disconnects ? originConnectionId : toConnectionId;

		if (connection != null) {
			if (room.name.Equals(relevantConnection, StringComparison.InvariantCultureIgnoreCase) && (!WorldWindow.connectionExtensionsEnabled || originConnectionId == relevantConnectionId)) {
				// self-connection
				conditionalConnectionsToAdd.Add(new ConditionalConnection(room, (uint)originConnectionId, relevantConnection, link) with {
					roomB = room,
					roomBExitID = (uint)originConnectionId,
					timeline = timeline,
					preProcessorConditions = preProcessorConditions
				});
				return true;
			}

			Room roomA = connection.roomA == room ? connection.roomA : connection.roomB;
			uint roomAID = connection.roomA == room && connection.roomAExitID == originConnectionId ? connection.roomAExitID : connection.roomBExitID;

			bool originalFound = false;
			bool toFound = disconnects;

			LogParser($"Looking for matching unpaired connections");
			for (int i = 0; i < conditionalConnectionsToAdd.Count; i++) {
				ConditionalConnection potentialMatch = conditionalConnectionsToAdd[i];
				LogParser($"checking {potentialMatch.roomA.name}<{potentialMatch.roomAExitID}> - {potentialMatch.roomB?.name ?? $"'{potentialMatch.roomBName}'"}<{potentialMatch.roomBExitID}>");
				LogParser($"this timeline: {(disconnects ? "X-" : "")}{string.Join(',', timelines)};");
				LogParser($"potentialMatch timeline: {(potentialMatch.timeline.timelineType == TimelineType.Except ? "X-" : "")}{string.Join(',', potentialMatch.timeline.timelines)};");
				if (!potentialMatch.timeline.timelines.SetEquals(timeline.timelines) || !preProcessorConditions.SequenceEqual(potentialMatch.preProcessorConditions)) {
					LogParser($"Nonmatching conditionals, skipping");
					continue;
				}

				// step 1: look for connections matching the original connection (which is being severed -> Except)
				if (!originalFound && potentialMatch.timeline.timelineType == TimelineType.Except) {
					bool roomAExitIDMatches = !WorldWindow.connectionExtensionsEnabled || currentConnectionId == -1 || potentialMatch.roomAExitID == (uint)currentConnectionId;
					bool roomBExitIDMatches = !WorldWindow.connectionExtensionsEnabled || potentialMatch.roomBExitID == null || originConnectionId == -1 || potentialMatch.roomBExitID == (uint)originConnectionId;
					if (potentialMatch.roomB == null && potentialMatch.roomBName.Equals(roomA.name, StringComparison.InvariantCultureIgnoreCase) && potentialMatch.roomA.name.Equals(currentConnection, StringComparison.InvariantCultureIgnoreCase) && roomAExitIDMatches && roomBExitIDMatches) {
						LogParser($"Found unpaired connection matching original connection. Setting roomB to {room.name}({originConnectionId})");
						conditionalConnectionsToAdd[i] = potentialMatch with {
							roomB = room,
							roomBExitID = (uint) originConnectionId
						};
						originalFound = true;
					}
				}

				// step 2: look for connections matching the to-connection (which is being added -> Only)
				if (!toFound && potentialMatch.timeline.timelineType == TimelineType.Only) {
					bool roomAExitIDMatches = !WorldWindow.connectionExtensionsEnabled || toConnectionId == -1 || potentialMatch.roomAExitID == (uint)toConnectionId;
					bool roomBExitIDMatches = !WorldWindow.connectionExtensionsEnabled || potentialMatch.roomBExitID == null || originConnectionId == -1 || potentialMatch.roomBExitID == (uint)originConnectionId;
					if (potentialMatch.roomB == null && potentialMatch.roomBName.Equals(roomA.name, StringComparison.InvariantCultureIgnoreCase) && potentialMatch.roomA.name.Equals(toConnection, StringComparison.InvariantCultureIgnoreCase) && roomAExitIDMatches && roomBExitIDMatches) {
						LogParser($"Found unpaired connection matching new connection. Setting roomB to {room.name}({originConnectionId})");
						conditionalConnectionsToAdd[i] = potentialMatch with {
							roomB = room,
							roomBExitID = (uint) originConnectionId
						};
						toFound = true;
					}
				}

				if (originalFound && toFound)
					return true;
			}

			if (!originalFound) {
				LogParser($"(A1) Adding original connection to unpaired connections: {{{string.Join(',', preProcessorConditions)}}}(X-{string.Join(',', timeline.timelines)}) {roomA.name}<{originConnectionId}> - '{currentConnection}'<{(currentConnectionId == -1 ? null : (uint)currentConnectionId)}>");
				conditionalConnectionsToAdd.Add(new ConditionalConnection(roomA, (uint)originConnectionId, currentConnection, link) {
					roomBExitID = currentConnectionId == -1 ? null : (uint)currentConnectionId,
					timeline = new Timeline(TimelineType.Except, [.. timelines]),
					preProcessorConditions = preProcessorConditions
				});
			}

			if (!toFound) {
				LogParser($"(A2) Adding new connection to unpaired connections: {{{string.Join(',', preProcessorConditions)}}}({string.Join(',', timeline.timelines)}) {roomA.name}<{originConnectionId}> - '{toConnection}'<{(toConnectionId == -1 ? null : (uint)toConnectionId)}>");
				conditionalConnectionsToAdd.Add(new ConditionalConnection(roomA, (uint)originConnectionId, toConnection, link) {
					roomBExitID = toConnectionId == -1 ? null : (uint)toConnectionId,
					timeline = new Timeline(TimelineType.Only, [.. timelines]),
					preProcessorConditions = preProcessorConditions
				});
			}

			return true;
		}
		LogParser($"No pre-existing connection found");

		if (originConnectionId == -1) {
			Logger.Warn("originConnectionId cannot be inferred");
			Logger.Warn($"> {link}");
			return false;
		}

		if (room.name.Equals(relevantConnection, StringComparison.InvariantCultureIgnoreCase) && (!WorldWindow.connectionExtensionsEnabled || originConnectionId == relevantConnectionId)) {
			// self-connection
			conditionalConnectionsToAdd.Add(new ConditionalConnection(room, (uint)originConnectionId, relevantConnection, link) with {
				roomB = room,
				roomBExitID = (uint)originConnectionId,
				timeline = timeline,
				preProcessorConditions = preProcessorConditions
			});
			return true;
		}

		LogParser($"Looking for matching unpaired connections");
		for (int i = 0; i < conditionalConnectionsToAdd.Count; i++) {
			ConditionalConnection connectionData = conditionalConnectionsToAdd[i];
			LogParser($"checking {connectionData.roomA.name}<{connectionData.roomAExitID}> - {connectionData.roomB?.name ?? $"'{connectionData.roomBName}'"}<{connectionData.roomBExitID}>");
			if (!connectionData.timeline.Match(timeline) || !preProcessorConditions.SequenceEqual(connectionData.preProcessorConditions)) {
				LogParser($"Nonmatching conditionals, skipping");
				continue;
			}
			bool roomAExitIDMatches = !WorldWindow.connectionExtensionsEnabled || relevantConnectionId == -1 || connectionData.roomAExitID == (uint)relevantConnectionId;
			bool roomBExitIDMatches = !WorldWindow.connectionExtensionsEnabled || connectionData.roomBExitID == null || originConnectionId == -1 || connectionData.roomBExitID == (uint)originConnectionId;
			if (connectionData.roomB == null && connectionData.roomA.name.Equals(relevantConnection, StringComparison.InvariantCultureIgnoreCase) && connectionData.roomBName.Equals(room.name, StringComparison.InvariantCultureIgnoreCase) && roomAExitIDMatches && roomBExitIDMatches) {
				LogParser($"Found matching unpaired connection. Setting roomB to {room.name}({originConnectionId})");
				conditionalConnectionsToAdd[i] = connectionData with {
					roomB = room,
					roomBExitID = (uint) originConnectionId
				};
				return true;
			}
		}

		bool makeExcept = disconnects ^ timeline.timelineType == TimelineType.Except;
		LogParser($"(B) Adding to unpaired connections: {{{string.Join(',', preProcessorConditions)}}}({(makeExcept ? "X-" : "")}{string.Join(',', timelines)}) {room.name}<{originConnectionId}> - '{relevantConnection}'<{(relevantConnectionId == -1 ? null : (uint)relevantConnectionId)}>");
		conditionalConnectionsToAdd.Add(new ConditionalConnection() {
			roomA = room,
			roomAExitID = (uint) originConnectionId,
			roomBName = relevantConnection,
			roomB = null,
			roomBExitID = relevantConnectionId == -1 ? null : (uint)relevantConnectionId,
			timeline = new Timeline(makeExcept ? TimelineType.Except : TimelineType.Only, [..timelines]),
			preProcessorConditions = preProcessorConditions,
			originLine = link
		});

		return true;
	}

	public static bool ParseWorld(string path) {
		List<ConnectionToAdd> connectionsToAdd = [];
		List<string> conditionalLinks = [];
		WorldParseState parseState = WorldParseState.None;
		WorldWindow.invalidCreatures = [];

		foreach (string line in File.ReadAllLines(path)) {
			if (line.IsNullOrEmpty() || line.StartsWith("//")) continue;

			if (line == "ROOMS") {
				if (parseState != WorldParseState.None) {
					Logger.Warn("Invalid world file. Failed to close " + parseState);
					return false;
				}

				parseState = WorldParseState.Rooms;
				Logger.Info("World - Rooms");
				continue;
			}

			if (line == "END ROOMS") {
				if (parseState != WorldParseState.Rooms) {
					Logger.Warn("Invalid world file. END ROOMS without matching ROOMS");
					return false;
				}

				parseState = WorldParseState.None;
				if (WorldWindow.region.offscreenDen == null) {
					WorldWindow.region.offscreenDen = new OffscreenRoom("offscreenden" + WorldWindow.region.acronym, "OffScreenDen_" + WorldWindow.region.acronym);
					WorldWindow.region.rooms.Add(WorldWindow.region.offscreenDen);
				}
				continue;
			}

			if (line == "CREATURES") {
				if (parseState != WorldParseState.None) {
					Logger.Warn("Invalid world file. Failed to close " + parseState);
					return false;
				}

				parseState = WorldParseState.Creatures;
				Logger.Info("World - Creatures");
				continue;
			}

			if (line == "END CREATURES") {
				if (parseState != WorldParseState.Creatures) {
					Logger.Warn("Invalid world file. END CREATURES without matching CREATURES");
					return false;
				}

				parseState = WorldParseState.None;
				continue;
			}

			if (line == "CONDITIONAL LINKS") {
				if (parseState != WorldParseState.None) {
					Logger.Warn("Invalid world file. Failed to close " + parseState);
					return false;
				}

				parseState = WorldParseState.ConditionalLinks;
				Logger.Info("World - Conditional Links");
				continue;
			}

			if (line == "END CONDITIONAL LINKS") {
				if (parseState != WorldParseState.ConditionalLinks) {
					Logger.Warn("Invalid world file. END CONDITIONAL LINKS without matching CONDITIONAL LINKS");
					return false;
				}

				parseState = WorldParseState.None;
				continue;
			}

			if (line == "BAT MIGRATION BLOCKAGES") {
				if (parseState != WorldParseState.None) {
					Logger.Warn("Invalid world file. Failed to close " + parseState);
					return false;
				}

				parseState = WorldParseState.BatMigrationBlockages;
				Logger.Info("World - Bat Migration Blockages");
				continue;
			}

			if (line == "END BAT MIGRATION BLOCKAGES") {
				if (parseState != WorldParseState.BatMigrationBlockages) {
					Logger.Warn("Invalid world file. END BAT MIGRATION BLOCKAGES without matching BAT MIGRATION BLOCKAGES");
					return false;
				}

				parseState = WorldParseState.None;
				continue;
			}

			if (parseState == WorldParseState.None) {
				WorldWindow.region.extraWorld += line + "\n";
			}
			else if (parseState == WorldParseState.Rooms) {
				ParseWorldRoom(line, ref connectionsToAdd);
			}
			else if (parseState == WorldParseState.Creatures) {
				if (!ParseWorldCreature(line)) {
					Logger.Warn("Invalid world creature " + line);
					WorldWindow.invalidCreatures.Add($"{line}");
					continue;
				}
			}
			else if (parseState == WorldParseState.ConditionalLinks) {
				conditionalLinks.Add(line);
			}
			else if (parseState == WorldParseState.BatMigrationBlockages) {
				Room? room = WorldWindow.region.rooms.FirstOrDefault(x => x.name.Equals(line, StringComparison.InvariantCultureIgnoreCase));
				if (room == null) {
					Logger.Warn($"No room {line} in bat migration blockages");
					continue;
				}

				room.data.blockedBatMigration = true;
			}
		}

		Logger.Info("Loading connections");

		foreach (ConnectionToAdd connectionData in connectionsToAdd) {
			if (connectionData.roomB == null || connectionData.roomBExitID == null) {
				Logger.Warn($"Failed to load connection from {connectionData.roomA.name}({connectionData.roomAExitID}) to {connectionData.roomB?.name ?? $"'{connectionData.roomBName}'"}({connectionData.roomBExitID})");
				continue;
			}
	
			if (!connectionData.roomA.ValidConnection(connectionData.roomAExitID) || !connectionData.roomB.ValidConnection(connectionData.roomBExitID.Value)) {
				Logger.Warn($"Failed to load connection from {connectionData.roomA.name}({connectionData.roomAExitID}) to {connectionData.roomB.name ?? $"'{connectionData.roomBName}'"}({connectionData.roomBExitID}) - Invalid connection indices; adding invalid connection");
			}

			Connection connection = new Connection(connectionData.roomA, connectionData.roomAExitID, connectionData.roomB, connectionData.roomBExitID.Value);
			WorldWindow.region.connections.Add(connection);
			connectionData.roomA.Connect(connection);
			if (connection.roomA != connection.roomB)
				connectionData.roomB.Connect(connection);
		}

		Logger.Info("Loaded connections");
		Logger.Info("Loading conditional links");

		List<ConditionalConnection> conditionalConnectionsToAdd = [];
		bool success = true;
		foreach (string link in conditionalLinks) {
			if (!ParseWorldConditionalLink(link, ref conditionalConnectionsToAdd)) {
				success = false;
				Logger.Warn($"Parse failed on link {link}");
			}
		}

		foreach (ConditionalConnection connectionData in conditionalConnectionsToAdd) {
			if (connectionData.roomB == null) {
				Logger.Warn("Conditional connection failed to load - missing room B");
				Logger.Warn($"Line: {connectionData.originLine}\n> {connectionData.roomA.name}({connectionData.roomAExitID}) - {connectionData.roomBName}({connectionData.roomBExitID})");
				continue;
			}

			if (connectionData.roomBExitID == null) {
				Logger.Warn("Conditional connection failed to load - missing connection B");
				Logger.Warn($"Line: {connectionData.originLine}\n> {connectionData.roomA.name}({connectionData.roomAExitID}) - {connectionData.roomBName}({connectionData.roomBExitID})");
				continue;
			}

			if (!connectionData.roomA.ValidConnection(connectionData.roomAExitID) || !connectionData.roomB.ValidConnection(connectionData.roomBExitID.Value)) {
				Logger.Warn("Conditional connection failed to load - invalid connection indices");
				Logger.Warn($"Line: {connectionData.originLine}\n> {connectionData.roomA.name}({connectionData.roomAExitID}) - {connectionData.roomB.name}({connectionData.roomBExitID})");
				continue;
			}

			Connection? connection = null;
			bool foundExistingConnection = false;
			foreach (Connection existingConnection in WorldWindow.region.connections) {
				if ((existingConnection.roomA == connectionData.roomA && existingConnection.roomAExitID == connectionData.roomAExitID &&
					existingConnection.roomB == connectionData.roomB && existingConnection.roomBExitID == connectionData.roomBExitID) ||
					(existingConnection.roomA == connectionData.roomB && existingConnection.roomAExitID == connectionData.roomBExitID &&
					existingConnection.roomB == connectionData.roomA && existingConnection.roomBExitID == connectionData.roomAExitID)) {
					connection = existingConnection;
					foundExistingConnection = true;
					break;
				}
			}

			connection ??= new Connection(connectionData.roomA, connectionData.roomAExitID, connectionData.roomB, connectionData.roomBExitID.Value);
			connection.conditional.conditions.Add(new(new(connectionData.preProcessorConditions), connectionData.timeline));
			if (!foundExistingConnection) {
				WorldWindow.region.connections.Add(connection);
				connectionData.roomA.Connect(connection);
				connectionData.roomB.Connect(connection);
			}
		}

		Logger.Info("Loaded conditional links");
		if (!success)
			PopupManager.Add(new InfoPopup("Issue encountered\nwhile loading links\ncheck log.txt for more info"));

		return true;
	}

	public static string GetRegionDisplayName(string worldPath) {
		string? displayNamePath = PathUtil.FindFile(PathUtil.Parent(worldPath), "displayname.txt");

		return displayNamePath == null ? "" : File.ReadAllText(displayNamePath).Trim();
	}

	private enum WorldFileType {
		none, //the file doesn't exist
		regular, //the file is a regular WorldFile
		modify //the file modifies another WorldFile
	}

	public static async void ImportWorld(string worldPath, (string, string)? lastExportPaths, bool showTutorial) {
		(bool success, WorldFileType type, string? message) = CheckImportFile(worldPath);

		if (success) {
			if (type == WorldFileType.regular)
				success = ImportWorldFile(worldPath, lastExportPaths, out message);
			if (type == WorldFileType.modify)
				success = ImportModifyingRegion(worldPath, out message);
		}

		if (!success) {
			Logger.Error(message ?? "Unknown error encountered while importing!");
			PopupManager.Add($"Importing world failed!\n{(message == null ? "" : $"{message}\n")}View log.txt for more info.");
		}
		else if (showTutorial)
			PopupManager.Add(new MarkdownPopup("docs/FloodForge-docs/docs/world_editor.md"));
	}

	private static (bool, WorldFileType, string?) CheckImportFile(string worldPath) {
		if (!File.Exists(worldPath)) {
			return (false, WorldFileType.none, "Cannot find world_XX.txt");
		}
		RecentFiles.AddPath(worldPath);
		
		Logger.Info($"File path: {worldPath}");
		if (Path.GetFileNameWithoutExtension(PathUtil.Parent(worldPath, 3)).Equals("modify", StringComparison.InvariantCultureIgnoreCase)) {
			return (true, WorldFileType.modify, null);
		}

		return (true, WorldFileType.regular, null);
	}

	private static bool ImportWorldFile(string worldPath, (string, string)? lastExportPaths, out string? message) {
		message = null;
		WorldWindow.importIncomplete = true;
		WorldWindow.worldHistory.Clear();

		roomAttractiveness.Clear();
		WorldWindow.Reset();
		WorldWindow.region.importFolderPath = PathUtil.Parent(worldPath);
		WorldWindow.region.exportFolderPath = lastExportPaths?.Item1!;
		WorldWindow.region.exportRoomsPath = lastExportPaths?.Item2!;
		WorldWindow.region.acronym = Path.GetFileNameWithoutExtension(worldPath);
		WorldWindow.region.acronym = WorldWindow.region.acronym[(WorldWindow.region.acronym.IndexOfReverse('_') + 1)..];
		WorldWindow.region.roomFilesLowerCase = null;
		Logger.Info($"Importing new region; worldPath: {worldPath}; acronym: {WorldWindow.region.acronym}");

		{
			// `world/xx/world_xx.txt` -> `world/regions.txt`
			string? regionsPath = Path.GetFileNameWithoutExtension(PathUtil.Parent(WorldWindow.region.importFolderPath))?.ToLowerInvariant() == "world" ? PathUtil.FindFile(PathUtil.Parent(WorldWindow.region.importFolderPath), "regions.txt") : null;
			if (regionsPath != null)
				WorldWindow.region.regionsPaths.Add(regionsPath);

			string main = PathUtil.Parent(WorldWindow.region.importFolderPath, 2);

			// `world/xx/world_xx.txt` -> `modify/world/regions.txt`
			regionsPath = PathUtil.FindDirectory(main, "modify");
			if (regionsPath != null)
				regionsPath = PathUtil.FindDirectory(regionsPath, "world");
			if (regionsPath != null) {
				regionsPath = PathUtil.FindFile(regionsPath, "regions.txt");
				if (regionsPath != null)
					WorldWindow.region.regionsPaths.Add(regionsPath);
			}

			// `mods/MOD/world/xx/world_xx.txt` -> `world/regions.txt`
			if (Path.GetFileNameWithoutExtension(PathUtil.Parent(main))?.ToLowerInvariant() == "mods") {
				regionsPath = PathUtil.FindDirectory(PathUtil.Parent(main, 2), "world");
				if (regionsPath != null) {
					regionsPath = PathUtil.FindFile(regionsPath, "regions.txt");
					if (regionsPath != null)
						WorldWindow.region.regionsPaths.Add(regionsPath);
				}
			}

			if(WorldWindow.region.regionsPaths.Count != 0)
				Logger.Info(string.Join(", ", WorldWindow.region.regionsPaths));
			else
				Logger.Info("No regions.txt paths found");
		}

		WorldWindow.region.acronym = WorldWindow.region.FindAcronym(WorldWindow.region.acronym);

		Logger.Info("Opening world ", WorldWindow.region.acronym);

		string? roomsPath = PathUtil.FindDirectory(PathUtil.Parent(WorldWindow.region.importFolderPath), WorldWindow.region.acronym + "-rooms");
		Logger.Info($"RoomsPath: {roomsPath ?? "NULL"}");
		if (roomsPath == null || roomsPath == "") {
			message = "Cannot find rooms directory";
			Logger.Error(message);
			return false;
		}
		WorldWindow.region.importRoomsPath = roomsPath;

		string? propertiesPath = PathUtil.FindFile(WorldWindow.region.importFolderPath, "properties.txt");
		if (propertiesPath != null) {
			Logger.Info("Loading properties");
			ParseProperties(propertiesPath);
		}

		Logger.Info("Loading world");

		if (!ParseWorld(worldPath)) return false;

		string? mapPath = PathUtil.FindFile(WorldWindow.region.importFolderPath, "map_" + WorldWindow.region.acronym + ".txt");
		if (mapPath != null) {
			Logger.Info("Loading map");
			if (!ParseMap(mapPath)) return false;
		}
		else {
			Logger.Info("Map file not found");
		}

		Logger.Info("Loading extra room data");

		foreach (Room room in WorldWindow.region.rooms) {
			if (room is OffscreenRoom) continue;

			foreach ((string, Dictionary<string, RoomAttractiveness>) attr in roomAttractiveness) {
				if (!attr.Item1.Equals(room.name, StringComparison.InvariantCultureIgnoreCase)) continue;

				room.data.attractiveness = attr.Item2;
			}
		}

		Logger.Info("Searching for display name");
		WorldWindow.region.displayName = GetRegionDisplayName(worldPath);

		Logger.Info("Retrieving persistent data");
		PersistentData.GetPersistentData(WorldWindow.region.acronym);

		Logger.Info("World file imported");

		WorldWindow.importIncomplete = false;

		if (WorldWindow.invalidCreatures.Count != 0) {
			string finalText = "Invalid creatures encountered:";
			int creaturesLogged = 0;
			foreach (string invalidCreature in WorldWindow.invalidCreatures) {
				if (finalText.Split('\n').Length > 10) {
					finalText += $"\n...{invalidCreature.Length - creaturesLogged} left";
					break;
				}
				finalText += $"\n{invalidCreature}";
				creaturesLogged++;
			}
			finalText += "\nCheck log.txt for more information";
			PopupManager.Add(finalText);
		}

		FilesystemPopup.SetPreviousDirectory(FilesystemPopup.DirectoryIndex.Rooms, WorldWindow.region.importRoomsPath);

		return true;
	}

	private static bool ImportModifyingRegion(string regionModifyFilePath, out string? message) {
		message = null;

		// mods/MOD/modify/world/XX/world_xx.txt
		Logger.Info($"Importing modify file {regionModifyFilePath}");

		string acronym = Path.GetFileNameWithoutExtension(regionModifyFilePath).Split('_')[^1];

		// mods/MOD/modify/world/XX/
		string regionModifyFolderPath = PathUtil.Parent(regionModifyFilePath);
		Logger.Info($"regionModifyFolderPath: {regionModifyFolderPath}");

		// mods/MOD/
		string modFolderPath = PathUtil.Parent(regionModifyFolderPath, 3);
		Logger.Info($"modFolderPath: {modFolderPath}");

		// mods/MOD/
		string? regionModID = FilesystemPopup.TryFindModName(modFolderPath);
		Logger.Info($"regionModID: {regionModID ?? "NULL"}");
		
		// mods/MOD/world/XX-rooms/
		string overwriteRoomsPath = Path.Combine(modFolderPath, "world", $"{acronym}-rooms");
		Logger.Info($"overwriteRoomsPath: {overwriteRoomsPath}");

		// streamingassets/mods/
		string modsFolderPath = PathUtil.Parent(modFolderPath);
		Logger.Info($"modsFolderPath: {modsFolderPath}");

		// streamingassets/
		string streamingAssetsPath = PathUtil.Parent(modsFolderPath);
		Logger.Info($"streamingAssetsPath: {streamingAssetsPath}");

		string? steamWorkshopPath = null;

		if (steamWorkshopPath == null) {
			Logger.Info($"finding workshop folder");
			// modsFolderPath = steamapps/common/Rain World/RainWorld_Data/StreamingAssets/

			// steamapps/
			string steamappsPath = PathUtil.Parent(streamingAssetsPath, 4);
			Logger.Info($"steamappsPath: {steamappsPath}");

			// steamapps/workshop/content/312520
			steamWorkshopPath = Path.Combine(steamappsPath, "workshop", "content", "312520");
			Logger.Info($"steamWorkshopPath: {steamWorkshopPath}");

			// TODO - add setting for overwriting the steam workshop folder path
		}

		List<(string, string?)> allMods = [ (streamingAssetsPath, "basegame") ]; // add basegame mod path so the requirement checks always succeed

		Logger.Info($"checking streamingassets folder");
		foreach (string modPath in Directory.GetDirectories(modsFolderPath)) {
			string? modID = FilesystemPopup.TryFindModName(modPath);
			Logger.Info($"path: {modPath}; ID: {modID ?? "NULL"}");
			allMods.Add((modPath, modID));
		}
		
		if (!Directory.Exists(steamWorkshopPath)) {
			Logger.Info($"directory {steamWorkshopPath} does not exist!");
		}
		else {
			Logger.Info($"checking workshop folder");
			foreach (string modPath in Directory.GetDirectories(steamWorkshopPath)) {
				string? modID = FilesystemPopup.TryFindModName(modPath);
				Logger.Info($"path: {modPath}; ID: {modID ?? "NULL"}");
				allMods.Add((modPath, modID));
			}
		}

		List<(string, string?)> orderedPaths = [];
		GetAllModRequirements(0, modFolderPath, regionModID, allMods, ref orderedPaths, out message);

		List<(string, string?)> filteredPaths = GetRelevantModPaths(orderedPaths, allMods, acronym);
		foreach((string modPath, string? _) in filteredPaths) {
			WorldMerger.ImportAndMergeRegion(modPath, acronym, out message);
		}

		message = "no problems encountered while importing modify file.";
		return false;
	}

	private static bool GetAllModRequirements(int depth, string modFolderPath, string? modID, List<(string, string?)> allMods, ref List<(string, string?)> orderedRequirements, out string? message) {
		message = null;
		string spacer = "";
		for (int i = 0; i < depth; i++)
			spacer += "    ";
		Logger.Info($"{spacer}CHECK {modID}");
		List<string>? modRequirements = modID == "basegame" ? [] : GetModInfoRequirements(modFolderPath, out message);
		if (modRequirements == null)
			return false;
		foreach (string modRequirement in modRequirements) {
			Logger.Info($"{spacer}  > {modRequirement}");
			bool modAlreadyOrdered = false;
			foreach ((string modPath, string? modID) mod in orderedRequirements) {
				if (mod.modID == modRequirement) {
					modAlreadyOrdered = true;
					Logger.Info($"{spacer}    ON LIST");
					break;
				}
			}
			if (!modAlreadyOrdered) {
				string? modRequirementPath = GetPathByModID(modRequirement, allMods);
				if (modRequirementPath != null)
					GetAllModRequirements(depth + 1, modRequirementPath, modRequirement, allMods, ref orderedRequirements, out message);
			}
		}
		orderedRequirements.Add((modFolderPath, modID));
		Logger.Info($"{spacer}<< add {modID} to list");
		return true;
	}

	private static List<string>? GetModInfoRequirements(string modFolderPath, out string? message) {
		message = null;
		// mods/MOD/modinfo.json
		if (!PathUtil.TryGetFile(modFolderPath, "modinfo.json", out string? modInfoFilePath)) {
			message = "Unable to find modinfo.json";
			Logger.Error($"Unable to find modinfo.json within {modFolderPath}");
			return null;
		}
		
		JsonNode? modInfoJSON = JsonArray.Parse(File.ReadAllText(modInfoFilePath));

		if (modInfoJSON == null) {
			message = $"Unable to parse modinfo.json";
			Logger.Error(message);
			return null;
		}

		JsonNode? requirementsJSON = modInfoJSON["requirements"];
		List<string> requirements = [ "basegame" ]; // add basegame by default; if the region is fully modded, this should not have any effect.

		foreach (JsonNode item in requirementsJSON!.AsArray()!) {
			string requirementName = item.GetValue<string>();
			requirements.Add(requirementName);
		}

		return requirements;
	}

	private static string? GetPathByModID(string idToFind, List<(string, string?)> allMods) {
		foreach ((string path, string? id) in allMods) {
			if (id == idToFind) {
				return path;
			}
		}
		return null;
	}

	private static List<(string, string?)> GetRelevantModPaths(List<(string, string?)> allRequirements, List<(string, string?)> allMods, string acronym) {
		List<(string, string?)> filteredPaths = [];
		foreach ((string modPath, string? modID) in allRequirements) {
			Logger.Info($"checking requirement {modID} for relevancy");

			if (ModIsRelevant(modPath, acronym)) {
				Logger.Info($"mod {modID} deemed relevant");
				filteredPaths.Add((modPath, modID));
			}
		}
		return filteredPaths;
	}

	private static bool ModIsRelevant(string path, string acronym) {
		// check if the mod modifies or overwrites the relevant region
		// path = MOD/

		bool result = false;

		// MOD/world/XX
		Logger.Info($"checking for MOD/world/{acronym}");
		if (Directory.Exists(Path.Combine(path, "world", acronym))) {
			Logger.Info($"Exists");
			result = true;
		}
		else
			Logger.Info($"Does not exist");

		// MOD/world/XX-rooms
		Logger.Info($"checking for MOD/world/{acronym}-rooms");
		if (Directory.Exists(Path.Combine(path, "world", $"{acronym}-rooms"))) {
			Logger.Info($"Exists");
			result = true;
		}
		else
			Logger.Info($"Does not exist");

		// MOD/modify/world/XX
		Logger.Info($"checking for MOD/modify/world/{acronym}");
		if (Directory.Exists(Path.Combine(path, "modify", "world", acronym))) {
			Logger.Info($"Exists");
			result = true;
		}
		else
			Logger.Info($"Does not exist");

		// REVIEW - should we check MOD/modify/world/XX-rooms as well?
		
		return result;
	}
}