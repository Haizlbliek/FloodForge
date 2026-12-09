using System.Diagnostics;
using FloodForge.Droplet;
using StbImageWriteSharp;
using Stride.Core.Extensions;

namespace FloodForge.World;

public static class WorldExporter {
	public static bool ExportFinished = true;
	
	private static HashSet<string> timelinesInRegion = new HashSet<string>(StringComparer.InvariantCultureIgnoreCase);
	private static Dictionary<string, string> warpNames = new Dictionary<string, string>(StringComparer.InvariantCultureIgnoreCase);

	public static bool ExportMap(out string? message) {
		message = null;

		timelinesInRegion.Clear();

		ExportFinished = false;

		bool isNewMap = !WorldWindow.HasImportPath;
		if (isNewMap) {
			WorldWindow.region.importFolderPath = WorldWindow.region.exportFolderPath;
			WorldWindow.region.importRoomsPath = WorldWindow.region.exportRoomsPath;
		}
		WorldWindow.invalidCreatures = [];

		Backup.Folder(WorldWindow.region.exportFolderPath);
		Backup.Folder(WorldWindow.region.exportRoomsPath);

		GatherTimelines();

		ExportMapFile();

		ExportWorldFile();

		ExportImageFile();

		ExportPropertiesFile();

		ExportDisplayName();

		ExportRooms();

		if (isNewMap)
			RecentFiles.AddPath(PathUtil.FindOrAssumeFile(WorldWindow.region.importFolderPath, $"world_{WorldWindow.region.acronym}.txt"));

		PersistentData.StorePersistentData(WorldWindow.region.acronym);

		if (WorldWindow.region.OldAcronym != WorldWindow.region.acronym)
			NameChanger.HandleRegionAcronymChange();

		ExportFinished = true;
		return true;
	}

	public static void GatherTimelines() {
		Logger.Info("Getting timelines");
		foreach (Room room in WorldWindow.region.rooms) {
			foreach (Condition condition in room.conditional.conditions) {
				if (condition.timeline.timelineType != TimelineType.All) {
					foreach (string timelineEntry in condition.timeline.timelines) {
						timelinesInRegion.Add(timelineEntry);
					}
				}
			}
		}
		foreach (Connection connection in WorldWindow.region.connections) {
			if (connection.invalid)
				continue;
			foreach (Condition condition in connection.conditional.conditions) {
				if (condition.timeline.timelineType != TimelineType.All) {
					foreach (string timelineEntry in condition.timeline.timelines) {
						timelinesInRegion.Add(timelineEntry);
					}
				}
			}
		}
		foreach (ReplaceRoom replaceRoom in WorldWindow.replaceRooms) {
			if (replaceRoom.condition.timeline.timelineType != TimelineType.All) {
				foreach (string timelineEntry in replaceRoom.condition.timeline.timelines) {
					timelinesInRegion.Add(timelineEntry);
				}
			}
		}
		Logger.Info("Final timelines: " + string.Join(", ", timelinesInRegion));
	}

	public static void ExportMapFile() {
		Logger.Info("Exporting map file");

		string fileName = $"map_{WorldWindow.region.acronym}.txt";
		string path = PathUtil.FindOrAssumeFile(WorldWindow.region.exportFolderPath, fileName);

		try {
			using StreamWriter writer = new StreamWriter(path, false);
			
			// delete existing timeline-specifying files in case the new export doesn't use those
			foreach (string timelineMapPath in Directory.GetFiles(WorldWindow.region.exportFolderPath)) {
				if (!timelineMapPath.EndsWith(fileName) && timelineMapPath.StartsWith(Path.Combine(WorldWindow.region.exportFolderPath, $"map_{WorldWindow.region.acronym}-")) && timelineMapPath.EndsWith(".txt"))
					File.Delete(timelineMapPath);
			}
			
			Dictionary<string, StreamWriter> timelineMapWriters = [];
			foreach (string timeline in timelinesInRegion) {
				string timelineFileName = $"map_{WorldWindow.region.acronym}-{timeline}.txt";
				try {
					string timelinePath = PathUtil.FindOrAssumeFile(WorldWindow.region.exportFolderPath, timelineFileName);
					StreamWriter timelineWriter = new StreamWriter(timelinePath, false);
					timelineMapWriters.Add(timeline, timelineWriter);
				}
				catch (Exception exception) {
					Logger.Error($"Error opening {timelineFileName}");
					Logger.Error($"> {exception}");
				}
			}
			Logger.Info("- Rooms");
			Vector2 topLeft = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
			Vector2 bottomRight = new Vector2(float.NegativeInfinity, float.NegativeInfinity);

			// when exporting and re-importing vanilla regions an offset is induced
			// this may originate in the exporting, parsing or both places
			int totalCount = 0;
			Vector2 averageCanonPosition = Vector2.Zero;
			Vector2 averageDevPosition = Vector2.Zero;

			foreach (Room room in WorldWindow.region.rooms) {
				averageCanonPosition += room.CanonPosition;
				averageDevPosition += room.DevPosition;
				totalCount++;

				if (room is OffscreenRoom)
					continue;

				float left = room.CanonPosition.x;
				float right = room.CanonPosition.x + room.width; // REVIEW - do right & top need to be extended by one for completely accurate map bounds?
				float top = room.CanonPosition.y - room.height;  // compare w/ existing regions, possibly
				float bottom = room.CanonPosition.y;

				topLeft.x = Math.Min(topLeft.x, left);
				bottomRight.x = Math.Max(bottomRight.x, right);
				topLeft.y = Math.Min(topLeft.y, top);
				bottomRight.y = Math.Max(bottomRight.y, bottom);
			}

			averageCanonPosition /= totalCount;
			averageDevPosition /= totalCount;

			foreach (ReplaceRoom replaceRoom in WorldWindow.replaceRooms) {
				float replaceLeft = replaceRoom.CanonPosition.x;
				float replaceRight = replaceRoom.CanonPosition.x + replaceRoom.replacingRoom.width; // same here
				float replaceTop = replaceRoom.CanonPosition.y - replaceRoom.replacingRoom.height;
				float replaceBottom = replaceRoom.CanonPosition.y;
				topLeft.x = Math.Min(topLeft.x, replaceLeft);
				bottomRight.x = Math.Max(bottomRight.x, replaceRight);
				topLeft.y = Math.Min(topLeft.y, replaceTop);
				bottomRight.y = Math.Max(bottomRight.y, replaceBottom);
			}

			foreach (Room room in WorldWindow.region.rooms) {
				Vector2 roomCornerVector = new Vector2(room.width, -room.height) * 0.5f;
				Vector2 canonPosition = (room.CanonPosition - averageCanonPosition + roomCornerVector) * 3.0f;
				Vector2 devPosition = (room.DevPosition - averageDevPosition + new Vector2(0f, -room.height)) * 2.0f;

				string line = $"{room.name}: " +
							$"{canonPosition.x:G12}><{canonPosition.y:G12}><" +
							$"{devPosition.x:G12}><{devPosition.y:G12}><" +
							$"{room.data.layer}><";

				if (room.data.subregion > -1) {
					line += WorldWindow.region.subregions[room.data.subregion];
				}
				
				if (room.conditional.ShowsOnMap())
					writer.WriteLine(line);
				
				foreach (KeyValuePair<string, StreamWriter> timelineMapWriter in timelineMapWriters) {
					bool skipForReplaceRoom = false;
					foreach (ReplaceRoom replaceRoom in room.replaceRooms) {
						if (replaceRoom.condition.timeline.OverlapsWith(timelineMapWriter.Key)) {
							skipForReplaceRoom = true;
							break;
						}
					}
					if (!skipForReplaceRoom && room.conditional.ShowsOnMap(timelineMapWriter.Key))
						timelineMapWriter.Value.WriteLine(line);
				}
			}
			
			Dictionary<Room, List<ReplaceRoom>> replaceRooms = [];
			foreach (ReplaceRoom room in WorldWindow.replaceRooms) {
				replaceRooms.TryAdd(room.replacedRoom, []);
				replaceRooms[room.replacedRoom].Add(room);
			}
			foreach (KeyValuePair<Room, List<ReplaceRoom>> keyValuePair in replaceRooms) {
				foreach (KeyValuePair<string, StreamWriter> timelineMapWriter in timelineMapWriters) {
					ReplaceRoom? replaceRoom = keyValuePair.Value.LastOrDefault(r => r.condition.timeline.OverlapsWith(timelineMapWriter.Key));
					if (replaceRoom == null)
						continue;
					Vector2 roomCornerVector = new Vector2(replaceRoom.replacingRoom.width, -replaceRoom.replacingRoom.height) * 0.5f;
					Vector2 canonPosition = (replaceRoom.CanonPosition - averageCanonPosition + roomCornerVector) * 3.0f;
					Vector2 devPosition = (replaceRoom.DevPosition - averageDevPosition + new Vector2(0f, -replaceRoom.replacingRoom.height)) * 2.0f;

					string line = $"{replaceRoom.replacedRoom.name}: " +
								$"{canonPosition.x:G12}><{canonPosition.y:G12}><" +
								$"{devPosition.x:G12}><{devPosition.y:G12}><" +
								$"{replaceRoom.replacedRoom.data.layer}><";

					if (replaceRoom.replacedRoom.data.subregion > -1) {
						line += WorldWindow.region.subregions[replaceRoom.replacedRoom.data.subregion];
					}
					
					timelineMapWriter.Value.WriteLine(line);
				}
			}

			Logger.Info("- FloodForge Data");
			foreach (Room room in WorldWindow.region.rooms) {
				if (room is OffscreenRoom || !room.data.ExtraFlags)
					continue;

				writer.Write($"//FloodForge;ROOM|{room.name}");
				if (room.data.hidden != 0)
					writer.Write("|hidden=" + room.data.hidden);
				if (!room.data.merge)
					writer.Write("|nomerge");
				if (!room.data.warpable)
					writer.Write("|nowarp");
				writer.WriteLine(); // floodforge notes can stay in one map file for ease of import.
			}

			Logger.Info("- Connections");
			foreach (Connection connection in WorldWindow.region.connections) {
				if (connection.invalid)
					continue;
				if (connection.roomA.data.hidden == 2 || connection.roomB.data.hidden == 2)
					continue;

				Vector2i connA = connection.roomA.GetShortcutEntranceRoomPoint(connection.roomAExitID);
				Vector2i connB = connection.roomB.GetShortcutEntranceRoomPoint(connection.roomBExitID);

				connA = new Vector2i(connA.x, connection.roomA.height - connA.y - 1);
				connB = new Vector2i(connB.x, connection.roomB.height - connB.y - 1);

				string line = $"Connection: " +
					$"{connection.roomA.name}," +
					$"{connection.roomB.name}," +
					$"{connA.x},{connA.y}," +
					$"{connB.x},{connB.y}," +
					$"{(int) connection.roomA.GetShortcutEntranceDirectionInt(connection.roomAExitID)}," +
					$"{(int) connection.roomB.GetShortcutEntranceDirectionInt(connection.roomBExitID)}";
				if (connection.conditional.ShowsOnMap())
					writer.WriteLine(line);
				foreach (KeyValuePair<string, StreamWriter> timelineMapWriter in timelineMapWriters) {
					if (connection.conditional.ShowsOnMap(timelineMapWriter.Key)) {
						if (connection.roomA.replaceRooms.Count != 0 || connection.roomB.replaceRooms.Count != 0) {
							Room replaceRoomA = connection.roomA;
							Room replaceRoomB = connection.roomB;
							foreach (ReplaceRoom replaceRoom in connection.roomA.replaceRooms) {
								if (replaceRoom.condition.timeline.OverlapsWith(timelineMapWriter.Key)) {
									replaceRoomA = replaceRoom.replacingRoom;
								}
							}
							foreach (ReplaceRoom replaceRoom in connection.roomB.replaceRooms) {
								if (replaceRoom.condition.timeline.OverlapsWith(timelineMapWriter.Key)) {
									replaceRoomB = replaceRoom.replacingRoom;
								}
							}
							Vector2i newConnA = replaceRoomA.GetShortcutEntranceRoomPoint(connection.roomAExitID);
							Vector2i newConnB = replaceRoomB.GetShortcutEntranceRoomPoint(connection.roomBExitID);

							newConnA = new Vector2i(newConnA.x, replaceRoomA.height - newConnA.y - 1);
							newConnB = new Vector2i(newConnB.x, replaceRoomB.height - newConnB.y - 1);
							
							string newLine = $"Connection: " +
								$"{connection.roomA.name}," +
								$"{connection.roomB.name}," +
								$"{newConnA.x},{newConnA.y}," +
								$"{newConnB.x},{newConnB.y}," +
								$"{(int) replaceRoomA.GetShortcutEntranceDirectionInt(connection.roomAExitID)}," +
								$"{(int) replaceRoomB.GetShortcutEntranceDirectionInt(connection.roomBExitID)}";
							timelineMapWriter.Value.WriteLine(newLine);
						}
						else
							timelineMapWriter.Value.WriteLine(line);
					}
				}
			}

			writer.Write(WorldWindow.region.extraMap);

			foreach (KeyValuePair<string, StreamWriter> kvp in timelineMapWriters) {
				Logger.Info(kvp.Key);
				kvp.Value?.Dispose();
			}
		}
		catch (Exception e) {
			Logger.Info($"Error opening {fileName}:\n{e}");
		}
	}

#region  Worldfile Exporting

	// TODO - make this a hundred times more compact (this is a naive implementation)
	// My first attempt at making this more compact resulted in a slight performance loss, for some reason. Seems like this exporter is less fundamentally inefficient than I thought.
	public static void ExportWorldFile() {
		Logger.Info("Exporting world file");
		
		Stopwatch stopwatch = Stopwatch.StartNew();
		ExportLog("");
		ExportLog("========================================");

		bool CEEE = WorldWindow.connectionExtensionsEnabled;
		if (CEEE)
			ExportLog("    connectionExtensions enabled!");

		ExportLog("");
		ExportLog("Rooms:");
		warpNames.Clear();
		List<ExportRoom> allRooms = [];
		foreach (Room room in WorldWindow.region.rooms.OrderBy(r => r.data.tags.Contains("GATE")).ThenBy(r => r.data.tags.Contains("SHELTER")).ThenBy(r => r.name)) {
			ExportLog($"    {room.name}");
			if (room is OffscreenRoom){
				ExportLog($"        offscreenroom, skipping");
				continue;
			}
			ExportRoom newRoom = new(room.name, room.data.tags, room.data.warpable, room.data.subregion, room.data.cameras.Count, new IDExit[room.roomExits.Count], room.conditional);
			allRooms.Add(newRoom);
			if (!newRoom.warpable)
				warpNames.Add(newRoom.name, newRoom.WarpableName);
		}

		ExportLog("");
		ExportLog("Finding Room Conditionals");
		List<ExportRoom> hideRooms = [];
		List<ExportRoom> exclusiveRooms = [];
		foreach (ExportRoom exportRoom in allRooms) {
			ExportLog($"    Check: {exportRoom};");
			foreach (Condition condition in exportRoom.conditional.conditions) {
				if (condition.timeline.timelineType == TimelineType.Only) {
					ExportLog($"    	Found: {condition.timeline.timelineType}; adding to exclusiveRooms");
					exclusiveRooms.Add(exportRoom);
					break;
				}
				if (condition.timeline.timelineType == TimelineType.Except) {
					ExportLog($"    	Found: {condition.timeline.timelineType}; adding to hideRooms");
					hideRooms.Add(exportRoom);
					break;
				}
			}
		}

		ExportLog("Connections:");
		List<ExportConnection> allConnections = [];
		foreach (Connection connection in WorldWindow.region.connections) {
			if (connection.invalid)
				continue;
			bool foundExclusiveCondition = false;
			foreach (Condition condition in connection.conditional.conditions) {
				if (condition.timeline.timelineType == TimelineType.Only)
					foundExclusiveCondition = true;
			}
			ExportConnection newExportConnection = new(new(connection.roomA.name, (int)connection.roomAExitID), new(connection.roomB.name, (int)connection.roomBExitID), connection.conditional, foundExclusiveCondition);
			ExportLog($"    Connection: {newExportConnection}");
			allConnections.Add(newExportConnection);
		}

		ExportLog("");
		ExportLog("Populating ExportRoom default connections");
		foreach (ExportRoom exportRoom in allRooms) {
			ExportLog($"    Populating {exportRoom.name}");
			for (int i = 0; i < exportRoom.connections.Length; i++) {
				foreach (ExportConnection exportConnection in allConnections) {
					if (exportConnection.isExclusive)
						continue;
					if ((exportConnection.roomA.roomName == exportRoom.name && exportConnection.roomA.exitID == i) ||
					(exportConnection.roomB.roomName == exportRoom.name && exportConnection.roomB.exitID == i)) {
						bool otherRoomisRoomB = exportConnection.roomA.roomName == exportRoom.name && exportConnection.roomA.exitID == i;
						IDExit idExitToSet = otherRoomisRoomB ? exportConnection.roomB : exportConnection.roomA;
						ExportLog($"        Found: {exportConnection}; set [{i}] -> {(idExitToSet.roomName.IsNullOrEmpty() ? "DISCONNECTED" : idExitToSet)}");
						exportRoom.connections[i] = idExitToSet;
						break;
					}
				}
			}
		}

		ExportLog("");
		ExportLog("Checking default state for special connections");
		Dictionary<string, List<string>> defaultSpecifyLists = [];
		bool anythingSpecified = false;
		foreach (ExportRoom exportRoom in allRooms)
			defaultSpecifyLists.Add(exportRoom.name, []);
		foreach (ExportRoom exportRoom in allRooms) {
			ExportLog($"    Checking {exportRoom.name}");
			List<string> namesEncountered = [];
			for (int exportRoomExit = 0; exportRoomExit < exportRoom.connections.Length; exportRoomExit++) {
				string foundName = exportRoom.connections[exportRoomExit].roomName;
				ExportLog($"        {exportRoomExit}: {foundName ?? "-"}");
				if (foundName == null)
					continue;
				if (namesEncountered.Contains(foundName)) {
					ExportLog($"            Duplicate found, added {exportRoom.name} to {foundName} specify list");
					defaultSpecifyLists[foundName].Add(exportRoom.name);
					anythingSpecified = true;
				}
				else
					namesEncountered.Add(foundName);
			}
		}
		if (!CEEE && anythingSpecified) {
			ExportLog("");
			Logger.Warn("Special connections found with connectionExtension support disabled."); // TODO - give user the option to enable at this point
		}

		ExportLog("");
		ExportLog("Finding encountered timelines");
		List<string> timelines = [];
		ExportLog("    Checking Rooms");
		foreach (ExportRoom exportRoom in allRooms) {
			foreach (Condition condition in exportRoom.conditional.conditions) {
				foreach (string conditionTimeline in condition.timeline.timelines) {
					if (!timelines.Contains(conditionTimeline)) {
						ExportLog($"        Found: {conditionTimeline}");
						timelines.Add(conditionTimeline);
					}
				}
			}
		}
		ExportLog("    Checking Connections");
		foreach (ExportConnection exportConnection in allConnections) {
			foreach (Condition condition in exportConnection.conditional.conditions) {
				foreach (string conditionTimeline in condition.timeline.timelines) {
					if (!timelines.Contains(conditionTimeline)) {
						ExportLog($"        Found: {conditionTimeline}");
						timelines.Add(conditionTimeline);
					}
				}
			}
		}

		ExportLog("");
		ExportLog("Initialising timelineSpecifyLists");
		Dictionary<string, Dictionary<string, Dictionary<string, PreProcessors>>> timelineSpecifyLists = [];

		ExportLog("");
		ExportLog("Running through found timelines");
		List<SpecifiedChange> specifiedChanges = [];
		foreach (string worldTimeline in timelines) {
			ExportLog($"");
			ExportLog($"Checking {worldTimeline}");
			List<TimelineRoom> roomsInTimeline = [];
			ExportLog($"    Finding timeline rooms");
			foreach (ExportRoom exportRoom in allRooms) {
				if (exportRoom.conditional.ShowsOnMap(worldTimeline)) {
					ExportLog($"        added {exportRoom}");
					roomsInTimeline.Add(new(exportRoom.name, [.. exportRoom.tags], exportRoom.warpable, exportRoom.subregion, exportRoom.cameraCount, new List<(IDExit, Condition?)>[exportRoom.connections.Length], exportRoom.conditional));
				}
			}

			List<ExportConnection> connectionsInTimeline = [];
			ExportLog("");
			ExportLog($"    Finding timeline connections");
			foreach (ExportConnection exportConnection in allConnections) {
				if (exportConnection.conditional.ShowsOnMap(worldTimeline)) {
					Conditional timelineConditional = exportConnection.conditional.GetConditionalForTimeline(worldTimeline);
					foreach (Condition item in timelineConditional.conditions) {
						ExportConnection singleConditionalConnection = new(exportConnection.roomA, exportConnection.roomB, new() { conditions = [new(item.preProcessors, item.timeline)] }, exportConnection.isExclusive);
						if (singleConditionalConnection.conditional.conditions.First().preProcessors.items.Count != 0 || singleConditionalConnection.conditional.conditions.First().timeline.timelineType != TimelineType.Except) {
							connectionsInTimeline.Add(singleConditionalConnection); // new instance to avoid modifying default
							ExportLog($"        added {singleConditionalConnection.conditional.conditions.First()}{singleConditionalConnection}");
						}
						else
							ExportLog($"        did not add {singleConditionalConnection.conditional.conditions.First()}{singleConditionalConnection}");
					}
					if (timelineConditional.conditions.Count == 0) {
						ExportConnection newConnection = new(exportConnection.roomA, exportConnection.roomB, new(), false);
						connectionsInTimeline.Add(newConnection); // new instance to avoid modifying default
						ExportLog($"        added {newConnection}");
					}
				}
			}

			ExportLog("");
			ExportLog($"    Populating ExportRoom connections for {worldTimeline}");
			foreach (TimelineRoom timelineRoom in roomsInTimeline) {
				ExportLog($"        Populating {timelineRoom.name}");
				for (int exitID = 0; exitID < timelineRoom.connections.Length; exitID++) {
					timelineRoom.connections[exitID] = [];
					foreach (ExportConnection timelineConnection in connectionsInTimeline) {						
						if ((timelineConnection.roomA.roomName == timelineRoom.name && timelineConnection.roomA.exitID == exitID) ||
						(timelineConnection.roomB.roomName == timelineRoom.name && timelineConnection.roomB.exitID == exitID)) {
							bool otherRoomisRoomB = timelineConnection.roomA.roomName == timelineRoom.name && timelineConnection.roomA.exitID == exitID;
							IDExit idExitToSet = otherRoomisRoomB ? timelineConnection.roomB : timelineConnection.roomA;
							ExportLog($"            Found: {timelineConnection}; add [{exitID}] -> {timelineConnection.conditional.conditions.FirstOrDefault()}{(idExitToSet.roomName.IsNullOrEmpty() ? "DISCONNECTED" : idExitToSet)}");
							timelineRoom.connections[exitID].Add((idExitToSet, timelineConnection.conditional.conditions.FirstOrDefault()));
						}
					}
				}
			}

			ExportLog("");
			ExportLog($"    Checking {worldTimeline} for special connections");
			timelineSpecifyLists.Add(worldTimeline, []);
			foreach (ExportRoom exportRoom in allRooms) // add all rooms to handle pair-fix changes later on
				timelineSpecifyLists[worldTimeline].Add(exportRoom.name, []);
			foreach (TimelineRoom timelineRoom in roomsInTimeline) {
				ExportLog($"        Checking {timelineRoom.name}");
				Dictionary<string, PreProcessors?> namesEncountered = [];
				for (int timelineRoomExit = 0; timelineRoomExit < timelineRoom.connections.Length; timelineRoomExit++) {
					foreach ((IDExit exit, Condition? condition) in timelineRoom.connections[timelineRoomExit]) {
						string foundName = exit.roomName;
						ExportLog($"            {timelineRoomExit}: {foundName ?? "-"}");
						if (foundName == null)
							continue;
						if (namesEncountered.TryGetValue(foundName, out PreProcessors? preProcessors)) {
							bool duplicate = (condition == null && preProcessors == null) || (condition != null && preProcessors != null && condition.preProcessors.Match(preProcessors));
							if (duplicate) {
								ExportLog($"                Duplicate found, added {timelineRoom.name} to {foundName} specify list");
								timelineSpecifyLists[worldTimeline][foundName].Add(timelineRoom.name, condition?.preProcessors ?? new());
							}
						}
						else
							namesEncountered.Add(foundName, condition?.preProcessors);
					}
				}
			}

			ExportLog("");
			ExportLog($"    Finding changes");
			List<TLChange> changes = [];
			foreach (TimelineRoom timelineRoom in roomsInTimeline) {
				ExportLog($"        Checking {timelineRoom}");
				ExportRoom matchingDefaultRoom = allRooms.First(r => r.name == timelineRoom.name);
				for (int exitIndex = 0; exitIndex < timelineRoom.connections.Length; exitIndex++) {
					IDExit defaultConnection = matchingDefaultRoom.connections[exitIndex];
					defaultConnection.roomName ??= "DISCONNECTED";

					if (timelineRoom.connections[exitIndex].Count == 0) {
						if (defaultConnection.roomName != "DISCONNECTED") {
							IDExit disconnectedExit = new("DISCONNECTED", 0);
							ExportLog($"            Change at [{exitIndex}]: {defaultConnection} -> DISCONNECTED; added");
							changes.Add(new(timelineRoom.name, exitIndex, defaultConnection, disconnectedExit, new()));
						}
						continue;
					}

					foreach ((IDExit exit, Condition? condition) in timelineRoom.connections[exitIndex]) {
						IDExit newConnection = exit;
						newConnection.roomName ??= "DISCONNECTED";
						if (defaultConnection.roomName != newConnection.roomName || (CEEE && (defaultConnection.exitID != newConnection.exitID))) {
							ExportLog($"            Change at [{exitIndex}]: {defaultConnection} -> {newConnection}{(condition != null ? $" {{{condition.preProcessors}}}" : "")}; added");
							changes.Add(new(timelineRoom.name, exitIndex, defaultConnection, newConnection, condition?.preProcessors ?? new()));
						}
						else
							ExportLog($"            No change at [{exitIndex}]: {defaultConnection} -> {newConnection}{(condition != null ? $" {{{condition.preProcessors}}}" : "")};");
					}
				}
			}

			ExportLog("");
			ExportLog("    Finding unpaired disconnections"); // Probably not really needed, but i'd rather be safe than have pathfinding get a one-way and break.
			List<TLChange> pairChanges = [];
			foreach (TLChange possibleUnpairedChange in changes) {
				ExportLog($"        Checking {possibleUnpairedChange}");
				if (possibleUnpairedChange.oldConnection.roomName == "DISCONNECTED") {
					ExportLog("            DISCONNECTED by default, skipping");
					continue;
				}
				TimelineRoom? pairedRoom = roomsInTimeline.FirstOrDefault(x => x.name == possibleUnpairedChange.oldConnection.roomName);
				if (pairedRoom == null) {
					ExportLog($"            Found unpaired disconnection");
					ExportRoom unpairedRoom = allRooms.First(x => x.name == possibleUnpairedChange.oldConnection.roomName);
					for (int i = 0; i < unpairedRoom.connections.Length; i++) {
						if (unpairedRoom.connections[i].roomName == possibleUnpairedChange.affectedRoom && (!CEEE || (unpairedRoom.connections[i].exitID == possibleUnpairedChange.exitID))) {
							TLChange changeToAdd = new(unpairedRoom.name, i, unpairedRoom.connections[i], new("DISCONNECTED", 0), possibleUnpairedChange.preProcessors);
							ExportLog($"            Added {changeToAdd}");
							pairChanges.Add(changeToAdd);
							break;
						}
					}
				}
				else
					ExportLog($"            Found pairedRoom {pairedRoom.name}");
			}
			ExportLog("    Adding pair-resolving changes");
			foreach (TLChange pairChange in pairChanges)
				changes.Add(pairChange);

			ExportLog("");
			ExportLog("    Ordering changes");
			List<TLChange> orderedChanges = [];
			for (int changeIndex = 0; changeIndex < changes.Count;) {
				TLChange changeToOrder = changes[changeIndex];
				ExportLog($"        Looking for conditionals related to: {changeToOrder}");
				List<TLChange> groupedChanges = [changeToOrder];
				for (int compareIndex = changeIndex + 1; compareIndex < changes.Count;) {
					TLChange changeToCompare = changes[compareIndex];
					bool match = ((changeToCompare.oldConnection.roomName == changeToOrder.affectedRoom && (!CEEE || changeToOrder.oldConnection.exitID == changeToCompare.exitID)) || 
						changeToCompare.newConnection.roomName == changeToOrder.affectedRoom && (!CEEE || changeToOrder.newConnection.exitID == changeToCompare.exitID)) && 
						((changeToOrder.preProcessors == null && changeToCompare.preProcessors == null) || 
						changeToOrder.preProcessors != null && changeToCompare.preProcessors != null && changeToOrder.preProcessors.Match(changeToCompare.preProcessors));
					if (match) {
						ExportLog($"            Found: {changeToCompare}");
						groupedChanges.Add(changeToCompare);
						changes.RemoveAt(compareIndex);
					}
					else
						compareIndex++;
				}
				if (groupedChanges.Count > 1) {
					ExportLog("        Adding ordered change");
					changes.RemoveAt(changeIndex);
					foreach (TLChange change in groupedChanges) {
						orderedChanges.Add(change);
					}
				}
				else {
					changeIndex++;
				}
			}
			ExportLog("    Adding unordered changes");
			foreach (TLChange change in changes) {
				orderedChanges.Add(change);
			}

			ExportLog("");
			ExportLog($"    Adding changes to specifiedChanges");
			foreach(TLChange change in orderedChanges) {
				specifiedChanges.Add(new(change, new(TimelineType.Only, [worldTimeline]), change.preProcessors));
			}
		}

		ExportLog("");
		if (!Settings.MergeSimilarConditionsOnExport)
			ExportLog("MergeSimilarConditionsOnExport set to false, adding unmerged changes");
		else
			ExportLog("Merging similar connection changes");
		List<SpecifiedChange> mergedSpecifiedChanges = [];
		for (int changeID = 0; changeID < specifiedChanges.Count; changeID++) {
			SpecifiedChange changeToMerge = specifiedChanges[changeID];
			if (Settings.MergeSimilarConditionsOnExport) {
				ExportLog($"    looking at ID {changeID}: {changeToMerge}");
				for (int otherID = changeID + 1; otherID < specifiedChanges.Count;) {
					SpecifiedChange otherChange = specifiedChanges[otherID];
					if (changeToMerge.Matches(otherChange, CEEE)) {
						ExportLog($"        matched with ID {otherID}: {otherChange}");
						otherChange.timeline.timelines.ForEach(x => changeToMerge.timeline.timelines.Add(x));
						specifiedChanges.RemoveAt(otherID);
					}
					else {
						otherID++;
					}
				}
				ExportLog($"    end");
			}
			mergedSpecifiedChanges.Add(changeToMerge);
		}

		ExportLog("");
		ExportLog("Composing world_XX.txt file");

		List<string> finalWorldFile = [];
		// REVIEW - separate by timeline?
		if (WorldWindow.replaceRooms.Count != 0 || hideRooms.Count != 0 || exclusiveRooms.Count != 0 || mergedSpecifiedChanges.Count != 0) {
			finalWorldFile.Add("CONDITIONAL LINKS");
			bool addSpace = false;
			if (WorldWindow.replaceRooms.Count != 0) {
				addSpace = true;

				foreach (ReplaceRoom replaceRoom in WorldWindow.replaceRooms)
					finalWorldFile.Add($"{replaceRoom.condition.preProcessors}{replaceRoom.condition.timeline} : REPLACEROOM : {GetWarpName(replaceRoom.replacedRoom.name)} : {replaceRoom.replacingRoom.name}");
			}
			if (hideRooms.Count != 0) {
				if (addSpace)
					finalWorldFile.Add("");
				addSpace = true;

				foreach (ExportRoom hideRoom in hideRooms) {
					foreach (Condition condition in hideRoom.conditional.conditions) {
						// Timeline is inverted here because it would otherwise be exported as X-[timeline], which Rain World doesn't accept
						finalWorldFile.Add($"{condition.preProcessors}{condition.timeline.Inverted()} : HIDEROOM : {GetWarpName(hideRoom.name)}");
					}
				}
			}
			if (exclusiveRooms.Count != 0) {
				if (addSpace)
					finalWorldFile.Add("");
				addSpace = true;

				foreach (ExportRoom exclusiveRoom in exclusiveRooms) {
					foreach (Condition condition in exclusiveRoom.conditional.conditions) {
						finalWorldFile.Add($"{condition.preProcessors}{condition.timeline} : EXCLUSIVEROOM : {GetWarpName(exclusiveRoom.name)}");
					}
				}
			}
			if (mergedSpecifiedChanges.Count != 0) {
				if (addSpace)
					finalWorldFile.Add("");

				foreach (SpecifiedChange specifiedChange in mergedSpecifiedChanges) {
					string finalLine = $"{specifiedChange.preProcessors}{specifiedChange.timeline} : {GetWarpName(specifiedChange.affectedRoom)} : ";
					if (specifiedChange.oldConnection.roomName.IsNullOrEmpty() || specifiedChange.oldConnection.roomName == "DISCONNECTED") {
						ExportRoom affectedRoom = allRooms.First(r => r.name == specifiedChange.affectedRoom);
						int disconnectedBeforeExit = 0;
						for (int exitID = 0; exitID < specifiedChange.exitID; exitID++) {
							if (affectedRoom.connections[exitID].roomName.IsNullOrEmpty())
								disconnectedBeforeExit++;
						}
						finalLine += $"{disconnectedBeforeExit + 1} : ";
					}
					else {
						finalLine += $"{GetWarpName(specifiedChange.oldConnection.roomName) + (CEEE && defaultSpecifyLists[specifiedChange.oldConnection.roomName].Contains(specifiedChange.affectedRoom) ? $"<{specifiedChange.oldConnection.exitID}>" : "")} : ";
					}
					bool specifyExitID = false;
					foreach (string timeline in specifiedChange.timeline.timelines) {
						if (timelineSpecifyLists[timeline][specifiedChange.affectedRoom].TryGetValue(specifiedChange.newConnection.roomName, out PreProcessors? value)) {
							value ??= new();
							if (value.Match(specifiedChange.preProcessors)) {
								specifyExitID = true;
								break;
							}
						}
					}
					finalLine += GetWarpName(specifiedChange.newConnection.roomName) + (CEEE && specifyExitID ? $"<{specifiedChange.newConnection.exitID}>" : "");
					finalWorldFile.Add(finalLine);
				}
			}
			finalWorldFile.Add("END CONDITIONAL LINKS");
			finalWorldFile.Add("");
		}

		finalWorldFile.Add("ROOMS");
		foreach (ExportRoom exportRoom in allRooms.OrderBy(r => r.tags.Contains("GATE") ? 0 : 1)
					.ThenBy(r => r.subregion)
					.ThenBy(room => room.tags.Contains("SHELTER") ? 0 : 1)
					.ThenBy(room => room.cameraCount)
					.ThenBy(room => room.name, StringComparer.OrdinalIgnoreCase)) {
			string finalLine = $"{GetWarpName(exportRoom.name)} : ";
			for (int i = 0; i < exportRoom.connections.Length; i++)
				finalLine += (i > 0 ? ", " : "") + (exportRoom.connections[i].roomName.IsNullOrEmpty() ? "DISCONNECTED" : (GetWarpName(exportRoom.connections[i].roomName) + ((CEEE && defaultSpecifyLists[exportRoom.name].Contains(exportRoom.connections[i].roomName)) ? $"<{exportRoom.connections[i].exitID}>" : "")));
			foreach (string tag in exportRoom.tags)
				finalLine += $" : {tag}";
			finalWorldFile.Add(finalLine);
		}
		finalWorldFile.Add("END ROOMS");

		finalWorldFile.Add("");
		// TODO - verify creature losslessness - not really rigorously verified yet
		finalWorldFile.Add("CREATURES");
		ExportCreatures(ref finalWorldFile);
		finalWorldFile.Add("END CREATURES");

		IOrderedEnumerable<Room> sortedMigrationRooms = WorldWindow.region.rooms
			.Where(room => room is not OffscreenRoom && room.data.blockedBatMigration)
			.OrderBy(room => room.data.tags.Contains("GATE") ? 0 : 1)
			.ThenBy(room => room.data.subregion)
			.ThenBy(room => room.data.tags.Contains("SHELTER") ? 0 : 1)
			.ThenBy(room => room.data.cameras.Count)
			.ThenBy(room => room.name, StringComparer.OrdinalIgnoreCase);

		if (sortedMigrationRooms.Any()) {
			finalWorldFile.Add("");
			finalWorldFile.Add("BAT MIGRATION BLOCKAGES");
			foreach (Room room in sortedMigrationRooms) {
				finalWorldFile.Add($"{GetWarpName(room.name)}");
			}
			finalWorldFile.Add("END BAT MIGRATION BLOCKAGES");
		}
		if (!WorldWindow.region.extraWorld.IsNullOrEmpty())
			WorldWindow.region.extraWorld.Split('\n').ForEach(finalWorldFile.Add);;
		
		string worldFileStringified = "";
		finalWorldFile.ForEach(l => worldFileStringified += "\n" + l);
		ExportLog($"\n---------------------------{worldFileStringified}\n---------------------------");
		ExportLog("Writing to file");
		try {
			string fileName = $"world_{WorldWindow.region.acronym}.txt";
			string path = PathUtil.FindOrAssumeFile(WorldWindow.region.exportFolderPath, fileName);
			File.WriteAllLines(path, finalWorldFile);
		}
		catch (Exception exception) {
			Logger.Error($"Error writing to world_{WorldWindow.region.acronym}.txt");
			Logger.Error($"> {exception}");
		}
		ExportLog("");
		ExportLog("End Exporter!");
		ExportLog("========================================");
		ExportLog("");
		Logger.Info($"Elapsed time: {stopwatch.Elapsed.TotalMilliseconds}ms");
		stopwatch.Stop();
	}

	private static string GetWarpName(string name) {
		return warpNames.TryGetValue(name, out string? value) ? value : name;
	}

	public static string GetFileName(string roomName) {
		return WorldWindow.region.roomFilesCasing switch {
			Region.RoomFileCasing.Unknown => roomName,
			Region.RoomFileCasing.Upper => roomName.ToUpperInvariant(),
			Region.RoomFileCasing.Lower => roomName.ToLowerInvariant(),
			_ => throw new NotImplementedException(),
		};
	}

	private static void ExportLog(string message) {
		if (Settings.DEBUGVerboseExportLog)
			Logger.Info(message);
	}

	public struct TLChange(string affectedRoom, int exitID, IDExit oldConnection, IDExit newConnection, PreProcessors preProcessors) {
		public string affectedRoom = affectedRoom;
		public int exitID = exitID;
		public IDExit oldConnection = oldConnection;
		public IDExit newConnection = newConnection;
		public PreProcessors preProcessors = preProcessors;
		public readonly override string ToString() {
			return $"{this.affectedRoom}({this.exitID}) {this.oldConnection} -> {this.newConnection}";
		}
	}

	public struct SpecifiedChange(TLChange change, Timeline timeline, PreProcessors preProcessors) {
		public string affectedRoom = change.affectedRoom;
		public int exitID = change.exitID;
		public IDExit oldConnection = change.oldConnection;
		public IDExit newConnection = change.newConnection;
		public Timeline timeline = timeline;
		public PreProcessors preProcessors = preProcessors;
		public readonly bool Matches (SpecifiedChange otherChange, bool CEEE) {
			return this.affectedRoom == otherChange.affectedRoom && this.exitID == otherChange.exitID && this.oldConnection.roomName == otherChange.oldConnection.roomName && this.newConnection.roomName == otherChange.newConnection.roomName
				&& (!CEEE || this.oldConnection.exitID == otherChange.oldConnection.exitID && this.newConnection.exitID == otherChange.newConnection.exitID)
				&& otherChange.preProcessors.Match(this.preProcessors);
		}
		public readonly override string ToString() {
			return $"{this.affectedRoom}({this.exitID}) {this.oldConnection} -> {this.newConnection}";
		}
	}

	public struct IDExit {
		public string roomName;
		public int exitID;

		public IDExit(string room, int exitID) {
			this.roomName = room;
			this.exitID = exitID;
		}

		public override readonly string ToString() {
			return $"{this.roomName ?? "DISCONNECTED"}{((this.roomName == null || this.roomName == "DISCONNECTED" )? "" : $"<{this.exitID}>")}";
		}
	}

	public class ExportRoom {
		public string name;
		public IDExit[] connections;
		public Conditional conditional;
		public HashSet<string> tags;
		public bool warpable;
		public string WarpableName {
			get {
				string nameToUse = this.name;
				if (!this.tags.Contains("GATE") && !this.warpable) {
					string[] splitName = nameToUse.Split('_');
					string newAcronym = "";
					foreach (char character in splitName[0])
						newAcronym += char.IsLower(character) ? char.ToUpper(character) : char.ToLower(character);
					splitName[0] = newAcronym;
					nameToUse = string.Join('_', splitName);
					ExportLog($"        nameToUse: {nameToUse}");
				}
				return nameToUse;
			}
		}
		
		// ordering information
		public int subregion;
		public int cameraCount;

		public ExportRoom(string name, HashSet<string> tags, bool warpable, int subregion, int cameraCount, IDExit[] connections, Conditional conditional) {
			this.name = name;
			this.connections = connections;
			this.conditional = conditional;
			this.tags = tags;
			this.warpable = warpable;
			this.subregion = subregion;
			this.cameraCount = cameraCount;
		}

		public override string ToString() {
			List<string> conditions = [];
			this.conditional.conditions.ForEach(c => conditions.Add(c.ToString()));
			return $"{(conditions.Count != 0 ? $"({string.Join(',', conditions)})" : "")}{this.name}";
		}
	}

	public class ExportConnection {
		public IDExit roomA;
		public IDExit roomB;
		public Conditional conditional;
		public bool isExclusive;
		public ExportConnection(IDExit roomA, IDExit roomB, Conditional conditional, bool isExclusive) {
			this.roomA = roomA;
			this.roomB = roomB;
			this.conditional = conditional;
			this.isExclusive = isExclusive;
		}

		public override string ToString() {
			return (this.conditional.conditions.Count != 0 ? string.Join(',', this.conditional.conditions) : "") + $"{this.roomA} - {this.roomB}";
		}
	}
	
	public class TimelineRoom {
		public string name;
		public List<(IDExit, Condition?)>[] connections;
		public Conditional conditional;
		public HashSet<string> tags;
		public bool warpable;
		public string WarpableName {
			get {
				string nameToUse = this.name;
				if (!this.tags.Contains("GATE") && !this.warpable) {
					string[] splitName = nameToUse.Split('_');
					string newAcronym = "";
					foreach (char character in splitName[0])
						newAcronym += char.IsLower(character) ? char.ToUpper(character) : char.ToLower(character);
					splitName[0] = newAcronym;
					nameToUse = string.Join('_', splitName);
					ExportLog($"        nameToUse: {nameToUse}");
				}
				return nameToUse;
			}
		}
		
		// ordering information
		public int subregion;
		public int cameraCount;

		public TimelineRoom(string name, HashSet<string> tags, bool warpable, int subregion, int cameraCount, List<(IDExit, Condition?)>[] connections, Conditional conditional) {
			this.name = name;
			this.connections = connections;
			this.conditional = conditional;
			this.tags = tags;
			this.warpable = warpable;
			this.subregion = subregion;
			this.cameraCount = cameraCount;
		}
	}

#endregion

#region Creature Exporting

	public static void ExportCreatures(ref List<string> finalWorldFile) {
		List<CreatureRoom> rooms = [];
		
		List<Room> orderedRooms = [.. WorldWindow.region.rooms.OrderBy(r => r == WorldWindow.region.offscreenDen)
			.ThenBy(room => room.name, StringComparer.OrdinalIgnoreCase)];

		List<Timeline> encounteredTimelines = [ Timeline.All ];
		
		ExportCreaturesLog("Finding creatures");
		foreach (Room room in orderedRooms) {
			ExportCreaturesLog($"    room: {room.name}");
			CreatureRoom thisCreatureRoom = new(room.name, room == WorldWindow.region.offscreenDen);

			for (int denIndex = 0; denIndex < room.dens.Count; denIndex++) {
				ExportCreaturesLog($"        den: {denIndex} (true index: {room.roomExitCount + denIndex})");
				Den den = room.GetDen01(denIndex);
				ExportDen exportDen = new(room.roomExitCount + denIndex);

				foreach (DenLineage lineage in den.creatures) {
					ExportCreaturesLog($"            checking lineage: starts with {lineage.type}");
					bool added = false;
					if (lineage.lineageTo == null) {
						ExportCreaturesLog($"                lineageTo == null");
						if (!string.IsNullOrEmpty(lineage.type) && lineage.count != 0) {
							ExportCreaturesLog($"                  > added new IndividualExportCreature");
							IndividualExportCreature exportCreature = new(lineage.type, lineage.tags, lineage.count, lineage.condition.timeline, [.. lineage.condition.preProcessors.items]);
							exportDen.exportCreatures.Add(exportCreature);
							added = true;
						}
					}
					else {
						ExportCreaturesLog($"                is lineage");
						ExportLineage exportLineage = new([], lineage.condition.timeline, [.. lineage.condition.preProcessors.items]);
						
						DenCreature currentCreature = lineage;
						while (currentCreature != null) {
							exportLineage.creatures.Add(new LineageExportCreature(currentCreature.type, currentCreature.tags, currentCreature.lineageChance));
							ExportCreaturesLog($"                  > added creature {currentCreature.type} to lineage");
							currentCreature = currentCreature.lineageTo!;
						}
						added = true;

						exportDen.lineages.Add(exportLineage);
					}
					if (added && !encounteredTimelines.Any(x => x.Match(lineage.condition.timeline))) {
						ExportCreaturesLog($"              > added timeline {lineage.condition.timeline} to encounteredTimelines");
						encounteredTimelines.Add(lineage.condition.timeline);
					}
				}

				if (exportDen.IsNotEmpty()) {
					ExportCreaturesLog($"          > added denID {exportDen.denID} to {thisCreatureRoom.name}");
					thisCreatureRoom.dens.Add(exportDen);
				}
			}

			if (thisCreatureRoom.dens.Count != 0) {
				ExportCreaturesLog($"      > added room {thisCreatureRoom.name} to rooms");
				rooms.Add(thisCreatureRoom);
			}
		}

		ExportCreaturesLog("Sorting timelines");
		encounteredTimelines = [.. encounteredTimelines.OrderBy(t => t.ToString())];

		List<(Timeline, List<CreatureRoom>)> perTimelineCreatureRooms = [];
		
		ExportCreaturesLog("Splitting creatureRooms per timeline");
		foreach (Timeline timeline in encounteredTimelines) {
			ExportCreaturesLog($"    looking at timeline {timeline}");
			List<CreatureRoom> timelineCreatureRooms = [];

			foreach (CreatureRoom creatureRoom in rooms) {
				ExportCreaturesLog($"        looking at room {creatureRoom.name}");
				CreatureRoom roomToWrite = new(creatureRoom.name, creatureRoom.isOffscreenDen);

				foreach (ExportDen den in creatureRoom.dens) {
					ExportCreaturesLog($"            checking denID {den.denID}");
					ExportDen denToWrite = new(creatureRoom.isOffscreenDen ? 0 : den.denID);

					foreach (IndividualExportCreature individual in den.exportCreatures) {
						ExportCreaturesLog($"                checking {individual.type}");
						if (individual.timeline.Match(timeline)) {
							denToWrite.exportCreatures.Add(individual);
							ExportCreaturesLog($"                  > added to exportCreatures");
						}
					}
					foreach (ExportLineage lineage in den.lineages) {
						ExportCreaturesLog($"                checking lineage starting with {lineage.creatures.First().type}");
						if (lineage.timeline.Match(timeline)) {
							ExportCreaturesLog($"                  > added to lineages");
							denToWrite.lineages.Add(lineage);
						}
					}
					if (denToWrite.IsNotEmpty()) {
						roomToWrite.dens.Add(denToWrite);
						ExportCreaturesLog($"              > added den to roomToWrite.dens");
					}
				}
				if (roomToWrite.IsNotEmpty()) {
					timelineCreatureRooms.Add(roomToWrite);
					ExportCreaturesLog($"          > added {roomToWrite.name} to timelineCreatureRooms");
				}
			}
			if (timelineCreatureRooms.Count != 0) {
				perTimelineCreatureRooms.Add((timeline, timelineCreatureRooms));
				ExportCreaturesLog($"      > added {timeline} list to perTimelineCreatureRooms");
			}
		}
		
		ExportCreaturesLog("Exporting creatures");
		bool firstTimeline = true;
		foreach ((Timeline timeline, List<CreatureRoom> creatureRooms) in perTimelineCreatureRooms) {
			ExportCreaturesLog($"    exporting {timeline}");
			if (firstTimeline) {
				firstTimeline = false;
			}
			else {
				finalWorldFile.Add("");
			}
			foreach (CreatureRoom creatureRoom in creatureRooms) {
				ExportCreaturesLog($"        exporting {creatureRoom.name}");
				creatureRoom.WriteIndividualCreatures(ref finalWorldFile, timeline);
			}
			foreach (CreatureRoom creatureRoom in creatureRooms) {
				creatureRoom.WriteLineages(ref finalWorldFile, timeline);
			}
		}

		bool firstGarbageWorm = true;

		foreach (Room room in WorldWindow.region.rooms) {
			if (room == WorldWindow.region.offscreenDen)
				continue;
			if (room.garbageWormDens.Count == 0)
				continue;
			
			if (firstGarbageWorm)
				finalWorldFile.Add("");
			firstGarbageWorm = false;

			foreach (GarbageWormDen worm in room.garbageWormDens) {
				if (worm.isInvalidGarbageWormDen || worm.count == 0)
					continue;
				string finalWorm = "";
				if (worm.timeline.timelineType != TimelineType.All) {
					finalWorm += $"({worm.timeline})";
				}

				finalWorm += $"{PreProcessors.ToString(worm.preProcessorConditions)}{GetWarpName(room.name)} : {room.GarbageWormHoleIndex}-{Mods.ExportCreatureName(worm.type)}";
				if (worm.count > 1)
					finalWorm += $"-{worm.count}";
				finalWorldFile.Add(finalWorm);
			}
		}


		if (!WorldWindow.region.extraWorldCreatures.IsNullOrEmpty())
			WorldWindow.region.extraWorldCreatures.Split('\n').ForEach(finalWorldFile.Add);
	}

	private static string ExportCreatureTags(List<DenCreature.Tag> tags) {
		if (tags.Count <= 0) {
			return "";
		}

		string finalTags = "";
		finalTags += "-{";
		bool first = true;
		foreach (DenCreature.Tag tag in tags) {
			if (!first)
				finalTags += ",";
			first = false;

			// TODO: Handle dynamically?
			if (tag.id.displayType == Mods.DisplayType.None) {
				finalTags += tag.id.id;
			}
			else {
				string name = Mods.ExportTagName(tag.id.id) + ":";
				if (tag.id == Mods.tags["polemimic_length"] || tag.id == Mods.tags["centipede_length"]) name = "";
				finalTags += $"{name}{(tag is DenCreature.IntegerTag intTag ? intTag.data : (tag is DenCreature.FloatTag floatTag ? floatTag.data : (tag is DenCreature.StringTag stringTag ? stringTag.data : "IDK LOL")))}";
			}
		}
		return finalTags + "}";
	}
	
	// REVIEW - separate DEBUG setting for this?
	private static void ExportCreaturesLog(string message) {
		if (Settings.DEBUGVerboseExportLog)
			Logger.Info(message);
	}

	public class CreatureRoom {
		public bool isOffscreenDen;
		public string name;
		public List<ExportDen> dens = [];

		public CreatureRoom(string name, bool isOffscreenDen) {
			this.name = isOffscreenDen ? "OFFSCREEN" : name;
			this.isOffscreenDen = isOffscreenDen;
		}

		public bool IsNotEmpty() {
			return this.dens.Count != 0;
		}

		public void WriteIndividualCreatures(ref List<string> finalWorldFile, Timeline timeline) {
			ExportCreaturesLog($"            looking for preProcessorConditions");

			List<string[]> uniquePreProcessors = [];
			foreach (ExportDen den in this.dens) {
				ExportCreaturesLog($"                checking den {den.denID}");
				List<string[]> denUniquePreProcessors = den.GetUniquePreProcessors();
				foreach (string[] denUniquePreProcessor in denUniquePreProcessors) {
					ExportCreaturesLog($"                    checking {PreProcessors.ToString(denUniquePreProcessor)}");
					bool foundExisting = false;
					foreach (string[] existingPreProcessorToCheck in uniquePreProcessors) {
						if (denUniquePreProcessor.SequenceEqual(existingPreProcessorToCheck)) {
							foundExisting = true;
						}
					}
					if (!foundExisting) {
						ExportCreaturesLog($"                      > added preprocessor to uniquePreProcessors");
						uniquePreProcessors.Add(denUniquePreProcessor);
					}
				}
			}

			ExportCreaturesLog($"            getting separated dens");

			List<ExportDen> allSeparatedDens = [];

			foreach (ExportDen den in this.dens) {
				List<ExportDen> denSeparatedDens = den.SplitDenByPreProcessors();
				foreach (ExportDen item in denSeparatedDens) {
					allSeparatedDens.Add(item);
				}
			}
			ExportCreaturesLog($"                final result:");
			foreach (ExportDen exportDen in allSeparatedDens) {
				ExportCreaturesLog($"                  > den {exportDen.denID}: {PreProcessors.ToString(exportDen.GetSingularPreProcessor())}");
			}

			ExportCreaturesLog($"            writing creatures");

			foreach (string[] preProcessorToCheck in uniquePreProcessors) {
				ExportCreaturesLog($"                finding mergeable dens for {PreProcessors.ToString(preProcessorToCheck)}");
				List<ExportDen> densToMerge = [];
				foreach (ExportDen den in allSeparatedDens) {
					ExportCreaturesLog($"                    checking den {den.denID} for merging");
					if (den.GetSingularPreProcessor().SequenceEqual(preProcessorToCheck)) {
						densToMerge.Add(den);
						ExportCreaturesLog($"                      > added den to densToMerge");
					}
				}

				if (densToMerge.Count == 0)
					continue;

				ExportCreaturesLog($"                writing mergeable dens");

				string finalCreature = "";

				if (!timeline.IsNeutral()) {
					finalCreature += $"({timeline})";
				}

				finalCreature += $"{PreProcessors.ToString(preProcessorToCheck)}{GetWarpName(this.name)} : ";

				bool first = true;

				foreach (ExportDen denToMerge in densToMerge) {
					foreach (IndividualExportCreature creature in denToMerge.exportCreatures) {
						if (!first)
							finalCreature += ", ";
						first = false;

						finalCreature += $"{denToMerge.denID}-{Mods.ExportCreatureName(creature.type)}";
						
						finalCreature += ExportCreatureTags(creature.tags);
						if (creature.count > 1)
							finalCreature += $"-{creature.count}";
					}
				}

				finalWorldFile.Add(finalCreature);
				ExportCreaturesLog($"                  > added \"{finalCreature}\" to finalWorldFile");
			}
		}

		public void WriteLineages(ref List<string> finalWorldFile, Timeline timeline) {
			foreach (ExportDen den in this.dens) {
				ExportCreaturesLog($"            checking lineages for den {den.denID}");
				foreach (ExportLineage lineage in den.lineages) {
					ExportCreaturesLog($"                exporting lineage {den.denID} ({timeline}){PreProcessors.ToString(lineage.preProcessorConditions)}");
					string finalLineage = "";

					if (lineage.timeline.timelineType != TimelineType.All && lineage.timeline.timelines.Count > 0) {
						finalLineage += $"({lineage.timeline})";
					}

					finalLineage += $"{PreProcessors.ToString(lineage.preProcessorConditions)}LINEAGE : {GetWarpName(this.name)} : {den.denID} : ";

					for (int lineageIndex = 0; lineageIndex < lineage.creatures.Count; lineageIndex++) {
						LineageExportCreature creature = lineage.creatures[lineageIndex];
						finalLineage += string.IsNullOrEmpty(creature.type) ? "NONE" : Mods.ExportCreatureName(creature.type);

						finalLineage += ExportCreatureTags(creature.tags);

						if (lineageIndex + 1 == lineage.creatures.Count) {
							finalLineage += "-0";
							break;
						}
						finalLineage += $"-{Math.Clamp(creature.lineageChance, 0.0f, 1.0f)}, ";
					}

					finalWorldFile.Add(finalLineage);
					ExportCreaturesLog($"                  > added \"{finalLineage}\" to finalWorldFile");
				}
			}
		}
	}

	public class ExportDen {
		public int denID;
		public List<ExportLineage> lineages = [];
		public List<IndividualExportCreature> exportCreatures = [];

		public ExportDen(int denID) {
			this.denID = denID;
		}

		public bool IsNotEmpty() {
			return this.lineages.Count != 0 || this.exportCreatures.Count != 0;
		}

		public List<ExportDen> SplitDenByPreProcessors() {
			ExportCreaturesLog($"                 << running SplitByIndividualPreProcessors on den {this.denID}");
			List<string[]> conditions = [];
			List<ExportDen> result = [];
			foreach (IndividualExportCreature creature in this.exportCreatures) {
				ExportCreaturesLog($"                 <<     checking creature {creature.type} {PreProcessors.ToString(creature.preProcessorConditions)}");
				bool foundMatch = false;
				ExportCreaturesLog($"                 <<     looking through previous conditions");
				for (int i = 0; i < result.Count; i++) {
					ExportCreaturesLog($"                 <<         checking {PreProcessors.ToString(conditions[i])}");
					if (conditions[i].SequenceEqual(creature.preProcessorConditions)) {
						ExportCreaturesLog($"                 <<           > match, adding creature to result[i].exportCreatures");
						result[i].exportCreatures.Add(creature);
						foundMatch = true;
						break;
					}
				}
				if (!foundMatch) {
					ExportCreaturesLog($"                 <<       > no match found, adding new split den to result");
					ExportDen newSplit = new ExportDen(this.denID);
					newSplit.exportCreatures.Add(creature);
					result.Add(newSplit);
					conditions.Add(creature.preProcessorConditions);
				}
			}
			ExportCreaturesLog($"                 << final result:");
			for (int i = 0; i < result.Count; i++) {
				ExportCreaturesLog($"                 <<   > den {result[i].denID}: {PreProcessors.ToString(conditions[i])}");
			}
			return result;
		}

		public string[] GetSingularPreProcessor() { // ASSUMES USAGE ON PREPROCESSOR-SPLIT DENS (see SplitByIndividualPreProcessors())
			string[]? preProcessors = null;
			foreach (IndividualExportCreature creature in this.exportCreatures) {
				if (preProcessors != null && !preProcessors.SequenceEqual(creature.preProcessorConditions)) {
					Logger.Error($"Multiple preProcessors detected in den! [{this.denID}]");
					Logger.Error($"Existing: {PreProcessors.ToString(preProcessors)}");
					Logger.Error($"New: {PreProcessors.ToString(creature.preProcessorConditions)}");
					return [];
				}
				else {
					preProcessors = creature.preProcessorConditions;
				}
			}
			return preProcessors ?? [];
		}

		public List<string[]> GetUniquePreProcessors() {
			List<string[]> uniquePreProcessors = [];
			foreach (IndividualExportCreature creature in this.exportCreatures) {
				if (uniquePreProcessors.Count == 0 || !uniquePreProcessors.Any(item => item.SequenceEqual(creature.preProcessorConditions))) {
					uniquePreProcessors.Add(creature.preProcessorConditions);
				}
			}
			return uniquePreProcessors;
		}
	}

	public class ExportLineage {
		public Timeline timeline;
		public string[] preProcessorConditions;
		public List<LineageExportCreature> creatures;

		public ExportLineage(List<LineageExportCreature> creatures, Timeline timeline, string[] preProcessorConditions) {
			this.creatures = creatures;
			this.timeline = timeline;
			this.preProcessorConditions = preProcessorConditions;
		}
	}

	public class IndividualExportCreature {
		public string type;
		public List<DenCreature.Tag> tags;
		public Timeline timeline;
		public string[] preProcessorConditions;
		public int count;

		public IndividualExportCreature(string type, List<DenCreature.Tag> tags, int count, Timeline timeline, string[] preProcessorConditions) {
			this.type = type;
			this.tags = tags;
			this.timeline = timeline;
			this.preProcessorConditions = preProcessorConditions;
			this.count = count;
		}
	}

	public class LineageExportCreature {
		public string type;
		public List<DenCreature.Tag> tags;
		public float lineageChance;

		public LineageExportCreature(string type, List<DenCreature.Tag> tags, float lineageChance = 0f) {
			this.type = type;
			this.tags = tags;
			this.lineageChance = lineageChance;
		}
	}

#endregion

	// REVIEW: this does not take into account preprocessorconditions - for example, Watcher's WAUA does not contain a "map_WAUA-Watcher.png",
	// whereas this method does end up creating one.
	// One possible solution might be to have the timeline getting simply ignore any rooms and connections that have preprocessorconditions?
	// but there's multiple other checks that would have to be added/changed to make sure it works in all cases, which is why I'm leaving this for REVIEW.
	public static void ExportImageFile() {
		Logger.Info("Exporting image file");

		string outputPath = PathUtil.FindOrAssumeFile(WorldWindow.region.exportFolderPath, $"map_{WorldWindow.region.acronym}.png");
		string mapPath = PathUtil.FindOrAssumeFile(WorldWindow.region.exportFolderPath, $"map_image_{WorldWindow.region.acronym}.txt");

		StreamWriter? mapFile = null;

		try {
			mapFile = new StreamWriter(mapPath, false);
		}
		catch (Exception exception) {
			Logger.Error($"Error creating map_image_{WorldWindow.region.acronym}.txt");
			Logger.Error($"> {exception}");
		}

		// delete existing timeline-specifying files in case the new export doesn't use those
		foreach (string path in Directory.GetFiles(WorldWindow.region.exportFolderPath)) {
			if (path != mapPath && path.StartsWith(Path.Combine(WorldWindow.region.exportFolderPath, $"map_image_{WorldWindow.region.acronym}-")) && path.EndsWith(".txt"))
				File.Delete(path);
		}

		Dictionary<string, StreamWriter?> timelineMapFiles = [];
		foreach (string timeline in timelinesInRegion) {
			string timelineMapPath = PathUtil.FindOrAssumeDirectory(WorldWindow.region.exportFolderPath, $"map_image_{WorldWindow.region.acronym}-{timeline}.txt");

			try {
				StreamWriter? timelineMapFile = new StreamWriter(timelineMapPath, false);
				timelineMapFiles.Add(timeline, timelineMapFile);
			}
			catch (Exception exception) {
				Logger.Error($"Error creating map_image_{WorldWindow.region.acronym}-{timeline}.txt");
				Logger.Error($"> {exception}");
			}
		}

		Vector2 topLeft = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
		Vector2 bottomRight = new Vector2(float.NegativeInfinity, float.NegativeInfinity);

		foreach (Room room in WorldWindow.region.rooms) {
			if (room is OffscreenRoom)
				continue;

			float left = room.CanonPosition.x;
			float right = room.CanonPosition.x + room.width;
			float top = room.CanonPosition.y - room.height;
			float bottom = room.CanonPosition.y;

			topLeft.x = Math.Min(topLeft.x, left);
			bottomRight.x = Math.Max(bottomRight.x, right);
			topLeft.y = Math.Min(topLeft.y, top);
			bottomRight.y = Math.Max(bottomRight.y, bottom);

		}

		foreach (ReplaceRoom replaceRoom in WorldWindow.replaceRooms) {
			float replaceLeft = replaceRoom.CanonPosition.x;
			float replaceRight = replaceRoom.CanonPosition.x + replaceRoom.replacingRoom.width;
			float replaceTop = replaceRoom.CanonPosition.y - replaceRoom.replacingRoom.height;
			float replaceBottom = replaceRoom.CanonPosition.y;
			topLeft.x = Math.Min(topLeft.x, replaceLeft);
			bottomRight.x = Math.Max(bottomRight.x, replaceRight);
			topLeft.y = Math.Min(topLeft.y, replaceTop);
			bottomRight.y = Math.Max(bottomRight.y, replaceBottom);
		}

		int layerHeight = Math.Max((int) (bottomRight.y - topLeft.y) + 20, 20);
		int textureWidth = Math.Max((int) (bottomRight.x - topLeft.x) + 20, 20);
		int textureHeight = layerHeight * 3;

		byte[] imageData = new byte[textureWidth * textureHeight * 3];

		Dictionary<string, byte[]> timelineImageData = [];
		foreach (string timeline in timelinesInRegion) {
			timelineImageData.Add(timeline, new byte[textureWidth * textureHeight * 3]);
		}

		for (int y = 0; y < textureHeight; y++) {
			for (int x = 0; x < textureWidth; x++) {
				int i = (y * textureWidth + x) * 3;
				if (Settings.DEBUGVisibleOutputPadding && (x < 10 || (y % layerHeight) < 10 || x >= textureWidth - 10 || (y % layerHeight) >= layerHeight - 10)) {
					imageData[i] = 0;
					imageData[i + 1] = 255;
					imageData[i + 2] = 255;
					foreach (byte[] image in timelineImageData.Values) {
						image[i] = 0;
						image[i + 1] = 255;
						image[i + 2] = 255;
					}
				}
				else {
					imageData[i] = 0;
					imageData[i + 1] = 255;
					imageData[i + 2] = 0;
					foreach (byte[] image in timelineImageData.Values) {
						image[i] = 0;
						image[i + 1] = 255;
						image[i + 2] = 0;
					}
				}
			}
		}

		foreach (Room room in WorldWindow.region.rooms) {
			if (room is OffscreenRoom || room.data.hidden == 2)
				continue;

			Vector2i roomPosition = new Vector2i(
				(int) (room.CanonPosition.x - topLeft.x),
				(int) (bottomRight.y - room.CanonPosition.y + room.height)
			);

			int layerXOffset = 10;
			int layerYOffset = (2 - room.data.layer) * layerHeight + 10;

			if (room.data.hidden == 1) { // if Hidden, draw the room as solid black
				if (room.conditional.ShowsOnMap())
					imageData = DrawRoomAtMapPosition(room, roomPosition, imageData, textureWidth, textureHeight, layerXOffset, layerYOffset, true);
				foreach (KeyValuePair<string, StreamWriter?> timelineWriter in timelineMapFiles) {
					bool skipForReplaceRoom = false;
					foreach (ReplaceRoom replaceRoom in room.replaceRooms) {
						if (replaceRoom.condition.timeline.OverlapsWith(timelineWriter.Key)) {
							skipForReplaceRoom = true;
							break;
						}
					}
					if (!skipForReplaceRoom && room.conditional.ShowsOnMap(timelineWriter.Key)) {
						timelineImageData[timelineWriter.Key] = DrawRoomAtMapPosition(room, roomPosition, timelineImageData[timelineWriter.Key], textureWidth, textureHeight, layerXOffset, layerYOffset, true);
					}
				}
				continue;
			}

			int mapfileRoomYPos = textureHeight - roomPosition.y - layerYOffset - room.height;

			if (room.conditional.ShowsOnMap()) {
				mapFile?.WriteLine($"{room.name}: {roomPosition.x + layerXOffset},{mapfileRoomYPos},{room.width},{room.height}");
			}
			foreach (KeyValuePair<string, StreamWriter?> timelineWriter in timelineMapFiles) {
				bool skipForReplaceRoom = false;
				foreach (ReplaceRoom replaceRoom in room.replaceRooms) {
					if (replaceRoom.condition.timeline.OverlapsWith(timelineWriter.Key)) {
						skipForReplaceRoom = true;
						break;
					}
				}
				if (!skipForReplaceRoom && room.conditional.ShowsOnMap(timelineWriter.Key)) {
					timelineWriter.Value?.WriteLine($"{room.name}: {roomPosition.x + layerXOffset},{mapfileRoomYPos},{room.width},{room.height}");
				}
			}

			if (room.conditional.ShowsOnMap())
				imageData = DrawRoomAtMapPosition(room, roomPosition, imageData, textureWidth, textureHeight, layerXOffset, layerYOffset);
			foreach (KeyValuePair<string, StreamWriter?> timelineWriter in timelineMapFiles) {
				bool skipForReplaceRoom = false;
				foreach (ReplaceRoom replaceRoom in room.replaceRooms) {
					if (replaceRoom.condition.timeline.OverlapsWith(timelineWriter.Key)) {
						skipForReplaceRoom = true;
						break;
					}
				}
				if (!skipForReplaceRoom && room.conditional.ShowsOnMap(timelineWriter.Key)) {
					timelineImageData[timelineWriter.Key] = DrawRoomAtMapPosition(room, roomPosition, timelineImageData[timelineWriter.Key], textureWidth, textureHeight, layerXOffset, layerYOffset);
				}
			}
		}

		// TODO - fix write to prioritise and only write the last replaceroom for each room
		Dictionary<Room, List<ReplaceRoom>> replaceRooms = [];
		foreach (ReplaceRoom room in WorldWindow.replaceRooms) {
			replaceRooms.TryAdd(room.replacedRoom, []);
			replaceRooms[room.replacedRoom].Add(room);
		}
		foreach (KeyValuePair<Room, List<ReplaceRoom>> keyValuePair in replaceRooms) {
			foreach (KeyValuePair<string, StreamWriter?> timelineWriter in timelineMapFiles) {
				ReplaceRoom? replaceRoom = keyValuePair.Value.LastOrDefault(r => r.condition.timeline.OverlapsWith(timelineWriter.Key));
				if (replaceRoom == null)
					continue;
				if (replaceRoom.replacedRoom.data.hidden == 2)
					continue;
				
				Vector2i replaceRoomPosition = new Vector2i(
					(int) (replaceRoom.CanonPosition.x - topLeft.x),
					(int) (bottomRight.y - replaceRoom.CanonPosition.y + replaceRoom.replacingRoom.height)
				);

				int layerXOffset = 10;
				int layerYOffset = (2 - replaceRoom.replacedRoom.data.layer) * layerHeight + 10;

				if (replaceRoom.replacedRoom.data.hidden == 1) { // if Hidden, draw the room as solid black
					timelineImageData[timelineWriter.Key] = DrawRoomAtMapPosition(replaceRoom.replacingRoom, replaceRoomPosition, timelineImageData[timelineWriter.Key], textureWidth, textureHeight, layerXOffset, layerYOffset, true);
					continue;
				}

				int mapfileRoomYPos = textureHeight - replaceRoomPosition.y - layerYOffset - replaceRoom.replacingRoom.height;

				timelineWriter.Value?.WriteLine($"{replaceRoom.replacedRoom.name}: {replaceRoomPosition.x + layerXOffset},{mapfileRoomYPos},{replaceRoom.replacingRoom.width},{replaceRoom.replacingRoom.height}");

				timelineImageData[timelineWriter.Key] = DrawRoomAtMapPosition(replaceRoom.replacingRoom, replaceRoomPosition, timelineImageData[timelineWriter.Key], textureWidth, textureHeight, layerXOffset, layerYOffset);
			}
		}

		mapFile?.Dispose();
		foreach (StreamWriter? writer in timelineMapFiles.Values) {
			writer?.Dispose();
		}

		try {
			{
				using Stream stream = File.OpenWrite(outputPath);
				ImageWriter writer = new ImageWriter();
				writer.WritePng(imageData, textureWidth, textureHeight, ColorComponents.RedGreenBlue, stream);
			}
			if (Settings.ExportPsdFiles) {
				string psdPath = Path.ChangeExtension(outputPath, ".psd");
				ImageUtil.WritePsd(psdPath, imageData, textureWidth, textureHeight);
			}

			foreach (KeyValuePair<string, byte[]> item in timelineImageData) {
				string image = PathUtil.FindOrAssumeFile(WorldWindow.region.exportFolderPath, $"map_{WorldWindow.region.acronym}-{item.Key}.png");

				using Stream stream = File.OpenWrite(image);
				ImageWriter writer = new ImageWriter();
				writer.WritePng(item.Value, textureWidth, textureHeight, ColorComponents.RedGreenBlue, stream);

				if (Settings.ExportPsdFiles) {
					string timelinePsdPath = Path.ChangeExtension(image, ".psd");
					ImageUtil.WritePsd(timelinePsdPath, item.Value, textureWidth, textureHeight);
				}
			}
			Logger.Info("Image file exported");
		}
		catch (Exception e) {
			Logger.Error($"Exporting image failed: {e.Message}");
		}
	}

	// REVIEW - optimise usage of this method by returning a byte[] of the room's image, and then overlaying that separately onto each relevant timeline map?
	// this would reduce the amount of times the same room is drawn, but might be counteracted by the increased cost of overlaying the new room?
	private static byte[] DrawRoomAtMapPosition(Room roomToDraw, Vector2i mapPosition, byte[] imageToDraw, int textureWidth, int textureHeight, int layerXOffset, int layerYOffset, bool fillBlack = false) {
		Vector2i topLeftRoomPosition = new(mapPosition.x + layerXOffset, mapPosition.y + layerYOffset - roomToDraw.height);
		for (int ox = 0; ox < roomToDraw.width; ox++) {
			for (int oy = 0; oy < roomToDraw.height; oy++) {
				int targetX = topLeftRoomPosition.x + ox;
				int targetY = topLeftRoomPosition.y + oy;

				if (targetX < 0 || targetX >= textureWidth || targetY < 0 || targetY >= textureHeight)
					continue;

				int i = (targetY * textureWidth + targetX) * 3;

				if (fillBlack) {
					imageToDraw[i] = 0;
					imageToDraw[i + 1] = 0;
					imageToDraw[i + 2] = 0;
					continue;
				}

				uint tile = roomToDraw.GetTile(ox, oy);
				uint tileType = tile & 15;

				byte r = 0, g = 0, b = 0;

				if (tileType == 0 || tileType == 4 || tileType == 5) {
					r = 255;
					g = 0;
				}
				if (tileType == 1) {
					r = 0;
					g = 0;
				}
				if (tileType == 2 || tileType == 3 || (tile & Room.FLAG_HORIZONTAL_POLE) != 0 || (tile & Room.FLAG_VERTICAL_POLE) != 0) {
					r = 153;
					g = 0;
				}

				if (roomToDraw.visuals.UnderTerrain(ox, oy, out bool slope)) {
					g = 0;
					if (slope) {
						r = Math.Min(r, (byte) 153);
					} else {
						r = 0;
					}
				}

				if (r > 0 && roomToDraw.visuals.Underwater(ox, oy)) {
					b = 255;
				}

				bool isBlack = r == 0 && g == 0 && b == 0;
				bool pixelIsGreen = imageToDraw[i] == 0 && imageToDraw[i + 2] == 0;
				if (!roomToDraw.data.merge || !isBlack || pixelIsGreen) {
					imageToDraw[i] = r;
					imageToDraw[i + 1] = g;
					imageToDraw[i + 2] = b;
				}
			}
		}
		return imageToDraw;
	}

	private static void ExportRoomAttr(StreamWriter writer, string name, Dictionary<string, RoomAttractiveness> attrs) {
		writer.Write($"Room_Attr: {name}: ");
		foreach (KeyValuePair<string, RoomAttractiveness> attr in attrs) {
			writer.Write(Mods.ExportCreatureName(attr.Key) + "-");
			if (attr.Value != RoomAttractiveness.Default)
				writer.Write(attr.Value.ToString());
			writer.Write(",");
		}
		writer.Write("\n");
	}

	public static void ExportPropertiesFile() {
		Logger.Info("Exporting properties file");

		using StreamWriter writer = new StreamWriter(PathUtil.FindOrAssumeFile(WorldWindow.region.exportFolderPath, "properties.txt"), false);
		writer.Write(WorldWindow.region.extraProperties);

		foreach (string subregion in WorldWindow.region.subregions) {
			writer.WriteLine($"Subregion: {subregion}");
		}

		if (!WorldWindow.region.defaultAttractiveness.IsNullOrEmpty()) {
			ExportRoomAttr(writer, "Default", WorldWindow.region.defaultAttractiveness);
		}

		foreach (Room room in WorldWindow.region.rooms) {
			if (room is OffscreenRoom)
				continue;
			if (room.data.attractiveness.IsNullOrEmpty())
				continue;

			ExportRoomAttr(writer, room.name, room.data.attractiveness);
		}

		foreach (KeyValuePair<int, Color> item in WorldWindow.region.overrideSubregionColors) {
			writer.WriteLine($"//FloodForge|SubregionColorOverride|{item.Key}|{item.Value}");
		}
	}

	public static void ExportDisplayName() {
		Logger.Info("Exporting displayname file");
		
		if (WorldWindow.region.displayName != "")
			File.WriteAllLines(PathUtil.FindOrAssumeFile(WorldWindow.region.exportFolderPath, "displayname.txt"), [WorldWindow.region.displayName]);
	}

	public static void ExportRooms() {
		List<Room> roomsToExport = [.. WorldWindow.region.rooms];
		WorldWindow.replaceReferenceRooms.ForEach(roomsToExport.Add);

		Logger.Info($"Exporting rooms to {WorldWindow.region.exportRoomsPath} ; updateRegionFiles: {Settings.UpdateRegionFiles}");
		foreach (Room room in roomsToExport) {
			if (!room.valid) {
				Logger.Info($"    skipping invalid room {room.name}"); // add exporting to the gates folder?
				continue;
			}
			if (room is OffscreenRoom)
				continue;
			if (room.data.tags.Contains("GATE")) {
				Logger.Info($"    skipping gate {room.name}"); // add exporting to the gates folder?
				continue;
			}
			bool roomNameChanged = room.OldName != room.name;
			bool deleteOldFiles = !room.retainOldFiles;
			bool sameFolderExport = Path.GetFullPath(WorldWindow.region.importFolderPath).Equals(Path.GetFullPath(WorldWindow.region.exportFolderPath));
			if (room.fileModified) {
				Logger.Info($"    loading room {room.name}");
				DropletWindow.LoadRoom(room, Vector2.Zero);
				Logger.Info($"    exporting room {room.name}");
				DropletWindow.Backup();
				RoomUtils.ExportGeometry(DropletWindow.LoadedRoom);
			}
			else {
				string geoFileSourcePath = Path.GetFullPath(room.path);
				string geoFileDestPath = Path.GetFullPath(Path.Combine(WorldWindow.region.exportRoomsPath, GetFileName(room.name) + ".txt"));
				if (!geoFileSourcePath.Equals(geoFileDestPath, StringComparison.InvariantCultureIgnoreCase) && File.Exists(geoFileSourcePath)) {
					if (roomNameChanged) {
						string[] originalFile = File.ReadAllLines(geoFileSourcePath);
						if (originalFile[0].Trim() == room.OldName)
							originalFile[0] = GetFileName(room.name);
						File.WriteAllLines(geoFileDestPath, originalFile);
					}
					else
						File.Copy(geoFileSourcePath, geoFileDestPath, true);
					if ((sameFolderExport || Settings.UpdateRegionFiles) && roomNameChanged && deleteOldFiles) {
						Backup.File(geoFileSourcePath);
						File.Delete(geoFileSourcePath);
					}
				}
				string settingsFileSourcePath = Path.GetFullPath(Path.Combine(PathUtil.Parent(room.path), room.OldName + $"_settings.txt"));
				string settingsFileDestPath = Path.GetFullPath(Path.Combine(WorldWindow.region.exportRoomsPath, GetFileName(room.name) + $"_settings.txt"));
				if (!settingsFileSourcePath.Equals(settingsFileDestPath, StringComparison.InvariantCultureIgnoreCase) && File.Exists(settingsFileSourcePath)) {
					File.Copy(settingsFileSourcePath, settingsFileDestPath, true);
					if ((sameFolderExport || Settings.UpdateRegionFiles) && roomNameChanged && deleteOldFiles) {
						Backup.File(settingsFileSourcePath);
						File.Delete(settingsFileSourcePath);
					}
				}
			}
			
			if (room.renderedImages.Count != 0) {
				Logger.Info($"    saving rendered images for room {room.name}");
				foreach ((string imageID, byte[] image) in room.renderedImages) {
					try {
						string imageOutputPath = Path.Combine(WorldWindow.region.exportRoomsPath, $"{GetFileName(room.name)}{imageID}.png");
						Logger.Info($"        saving {imageOutputPath}");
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
			else {
				Logger.Info($"    copying images for room {room.name};");
				for (int i = 1; i <= room.data.cameras.Count; i++) {
					string imageSourcePath = Path.GetFullPath(Path.Combine(PathUtil.Parent(room.path), room.OldName + $"_{i}.png"));
					string imageDestPath = Path.GetFullPath(Path.Combine(WorldWindow.region.exportRoomsPath, GetFileName(room.name) + $"_{i}.png"));
					if (!imageSourcePath.EndsWith(imageDestPath, StringComparison.InvariantCultureIgnoreCase) && File.Exists(imageSourcePath)) {
						File.Copy(imageSourcePath, imageDestPath, true);
						if ((sameFolderExport || Settings.UpdateRegionFiles) && roomNameChanged && deleteOldFiles) {
							Backup.File(imageSourcePath);
							File.Delete(imageSourcePath);
						}
					}
				}
			}
			if (roomNameChanged) {
				if ((sameFolderExport || Settings.UpdateRegionFiles) && deleteOldFiles)
					room.path = Path.Combine(PathUtil.Parent(room.path), GetFileName(room.name) + ".txt");
				room.oldName = null;
				room.retainOldFiles = true;
			}
		}
		Logger.Info($"done");
	}
}