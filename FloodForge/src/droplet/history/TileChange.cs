using FloodForge.Droplet;

namespace FloodForge.History;

public class TileChange : Change {
	readonly int index;
	readonly uint oldValue;
	readonly uint newValue;

	public TileChange(Vector2i tile, uint oldValue, uint newValue) {
		this.index = tile.x * DropletWindow.LoadedRoom.height + tile.y;
		this.oldValue = oldValue;
		this.newValue = newValue;
	}

	public override void Redo() {
		DropletWindow.LoadedRoom.geometry[this.index] = this.newValue;
	}

	public override void Undo() {
		DropletWindow.LoadedRoom.geometry[this.index] = this.oldValue;
	}
}