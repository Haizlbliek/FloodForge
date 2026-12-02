using FloodForge.Popups;
using FloodForge.World;

namespace FloodForge.Droplet;

public static partial class DropletWindow {
	private static readonly Vector2 cameraSizeTiles = new Vector2(70, 40);
	private static readonly Vector2 cameraSizeLarge = new Vector2(68.3f, 38.4f);
	private static readonly Vector2 cameraSizeSmall = new Vector2(51.2f, 38.4f);

	private static RoomData.Camera? selectedCamera;
	private static RoomData.Camera? draggingCamera = null;
	private static int draggingCameraAngle = -1;
	private static Vector2 dragStart;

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

	private static void UpdateCameraTab() {
		if (!Mouse.Left) {
			draggingCamera = null;
			draggingCameraAngle = -1;
		}

		Program.gl.Enable(EnableCap.Blend);
		int i = 1;
		bool newSelectedCamera = false;
		foreach (RoomData.Camera camera in LoadedRoom.data.cameras) {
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
			LoadedRoom.data.cameras.Add(new RoomData.Camera() {
				position = (transformedMouse * Vector2.NegY - cameraSizeTiles * 0.5f) * 20f,
			});
			selectedCamera = LoadedRoom.data.cameras[^1];
		}

		if (Input.JustPressed(Keybind.Delete) && selectedCamera != null) {
			if (LoadedRoom.data.cameras.Count == 1) {
				PopupManager.Add(new InfoPopup("Cannot delete last camera"));
			}
			else {
				LoadedRoom.data.cameras.Remove(selectedCamera);
				selectedCamera = null;
			}
		}
	}

	private static void UpdateNotCameraTab() {
		if (!showObjects) return;

		Program.gl.Enable(EnableCap.Blend);
		foreach (RoomData.Camera camera in LoadedRoom.data.cameras) {
			Vector2 center = camera.position / 20f + cameraSizeTiles * 0.5f;
			Immediate.Color(0.0f, 1.0f, 0.0f);
			UI.StrokeRect(Rect.FromSize(camera.position.x / 20f, -camera.position.y / 20f, cameraSizeTiles.x, -cameraSizeTiles.y));
			UI.StrokeRect(Rect.FromSize(center.x - cameraSizeSmall.x * 0.5f, -center.y - cameraSizeSmall.y * 0.5f, cameraSizeSmall.x, cameraSizeSmall.y));
		}
		Program.gl.Disable(EnableCap.Blend);
	}
}