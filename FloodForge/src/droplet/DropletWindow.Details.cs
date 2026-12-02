using FloodForge.History;
using FloodForge.World;

namespace FloodForge.Droplet;

public static partial class DropletWindow {
	private static Node? movingNode = null;

	private static int trashCanState = 0;
	private static Rect trashCanRect;

	private static void DrawTerrain() {
		LoadedRoom.DrawTerrain(new Vector2(roomRect.x0, roomRect.y0));
	}

	private static void UpdateDetailsTab() {
		trashCanRect = Rect.FromSize(-Main.screenBounds.x + 0.01f, -Main.screenBounds.y + 0.01f, 0.1f, 0.1f);

		DrawTerrain();

		Node? hoveringNode = null;
		Vector2 nodeMouse = new Vector2(transformedMouse.x, transformedMouse.y + roomRect.Height) * 20f;
		float mouseDistance = 0.3f * cameraScale;
		foreach (DevObject devObject in LoadedRoom.data.objects) {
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
				LoadedRoom.visuals.terrainNeedsRefresh = true;
			}
			if (movingNode.devObject is AirPocketObject) {
				LoadedRoom.visuals.waterNeedsRefresh = true;
			}

			if (!Mouse.Left) {
				if (needsDeleted) {
					LoadedRoom.data.objects.Remove(movingNode.devObject);
				}

				hoveringNode = null;
				movingNode = null;
			}
		}
		else {
			trashCanState = 0;

			if (!blockMouse && Input.Pressed(Keybind.SetWaterLevel) && LoadedRoom.data.waterHeight != -1) {
				int oldHeight = LoadedRoom.data.waterHeight;
				LoadedRoom.data.waterHeight = LoadedRoom.height - mouseTile.y - 1;
				if (LoadedRoom.data.waterHeight < 0) LoadedRoom.data.waterHeight = 0;
				if (LoadedRoom.data.waterHeight != oldHeight) {
					LoadedRoom.visuals.waterNeedsRefresh = true;
					dropletHistory.Apply(new VariableChange<int>(oldHeight, LoadedRoom.data.waterHeight, h => {
						LoadedRoom.data.waterHeight = h;
						LoadedRoom.visuals.waterNeedsRefresh = true;
						LoadedRoom.visuals.Refresh();
					}));
				}
			}
		}

		LoadedRoom.visuals.Refresh();
	}

	private static void UpdateNotDetailsTab() {
		if (!showObjects) return;

		DrawTerrain();

		foreach (DevObject devObject in LoadedRoom.data.objects) {
			if (!devObject.ShowInDroplet) continue;

			devObject.Draw(new Vector2(roomRect.x0, roomRect.y0));
		}
	}

	private static void DrawDetailsSidebar(Rect sidebar) {
		bool hasWater = LoadedRoom.data.waterHeight != -1;

		if (UI.CheckBox(Rect.FromSize(sidebar.x0 + 0.01f, sidebar.y1 - 0.06f, 0.05f, 0.05f), ref LoadedRoom.data.enclosedRoom)) 
			dropletHistory.Apply(new VariableChange<bool>(!LoadedRoom.data.enclosedRoom, LoadedRoom.data.enclosedRoom, b => LoadedRoom.data.enclosedRoom = b));

		if (UI.CheckBox(Rect.FromSize(sidebar.x0 + 0.01f, sidebar.y1 - topBarHeight, 0.05f, 0.05f), ref hasWater))
			dropletHistory.Apply(new VariableChange<int>(LoadedRoom.data.waterHeight, hasWater ? LoadedRoom.height / 2 : -1, h => {
				LoadedRoom.data.waterHeight = h;
				LoadedRoom.visuals.waterNeedsRefresh = true;
				LoadedRoom.visuals.Refresh();
			}));

		if (UI.CheckBox(Rect.FromSize(sidebar.x0 + 0.01f, sidebar.y1 - 0.18f, 0.05f, 0.05f), ref LoadedRoom.data.waterInFront))
			dropletHistory.Apply(new VariableChange<bool>(!LoadedRoom.data.waterInFront, LoadedRoom.data.waterInFront, b => LoadedRoom.data.waterInFront = b));

		if (!hasWater) {
			LoadedRoom.data.waterHeight = -1;
		}
		else if (LoadedRoom.data.waterHeight == -1) {
			LoadedRoom.data.waterHeight = LoadedRoom.height / 2;
			LoadedRoom.visuals.waterNeedsRefresh =true;
			LoadedRoom.visuals.Refresh();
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
				LoadedRoom.data.objects.Add(newObject);
				dropletHistory.Apply(new ObjectAddChange(LoadedRoom, newObject, true));

				if (newObject is TerrainHandleObject) LoadedRoom.visuals.terrainNeedsRefresh = true;
				if (newObject is AirPocketObject) LoadedRoom.visuals.waterNeedsRefresh = true;
			}

			currentButtonY -= 0.06f;
		}

		if (trashCanState > 0) {
			Immediate.Color(trashCanState == 2 ? Color.Red : Color.White);
			UI.StrokeRect(trashCanRect);
			UI.font.Write("Trash", -Main.screenBounds.x + 0.06f, -Main.screenBounds.y + 0.13f, 0.03f, Font.Align.MiddleCenter);
		}
	}
}