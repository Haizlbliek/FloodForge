using FloodForge.Droplet;

namespace FloodForge.History;

public class ResizeChange : Change {
	readonly uint[] oldGeo;
	readonly uint[] newGeo;
	Vector2i oldSize;
	Vector2i newSize;

	public ResizeChange(uint[] oldGeo, uint[] newGeo, Vector2i oldSize, Vector2i newSize) {
		this.oldGeo = oldGeo;
		this.newGeo = newGeo;
		this.oldSize = oldSize;
		this.newSize = newSize;
	}
	public override void Redo() {
		DropletWindow.LoadedRoom.width = this.newSize.x;
		DropletWindow.LoadedRoom.height = this.newSize.y;
		DropletWindow.LoadedRoom.geometry = this.newGeo;
	}

	public override void Undo() {
		DropletWindow.LoadedRoom.width = this.oldSize.x;
		DropletWindow.LoadedRoom.height = this.oldSize.y;
		DropletWindow.LoadedRoom.geometry = this.oldGeo;
	}
}