using Silk.NET.GLFW;
using Silk.NET.Input;

namespace FloodForge;

public readonly struct Keybind {
	public static Keybind Undo = Of(Key.Z, KeyModifiers.Control, KeyModifiers.Super);
	public static Keybind Redo = Of(Key.Y, KeyModifiers.Control).Or(Key.Z, KeyModifiers.Shift | KeyModifiers.Control);
	public static Keybind Copy = Of(Key.C, KeyModifiers.Control);
	public static Keybind Cut = Of(Key.X, KeyModifiers.Control);
	public static Keybind Paste = Of(Key.V, KeyModifiers.Control);
	public static Keybind ModifySnap = Of(KeyModifiers.Control);

	public static Keybind Accept = Of(Key.Enter);
	public static Keybind Cancel = Of(Key.Escape);
	public static Keybind ToggleFullscreen = Of(Key.F11);
	public static Keybind ToggleDevTools = Of(Key.F3);

	public static Keybind OpenSplash = Of(Key.S, KeyModifiers.Alt);
	public static Keybind OpenTutorial = Of(Key.T, KeyModifiers.Alt);
	public static Keybind Delete = Of(Key.X).Or(Key.Backspace).Or(Key.Delete);
	public static Keybind Search = Of(Key.F, KeyModifiers.Control);
	public static Keybind MoveToFront = Of(Key.I);
	public static Keybind ChangeSubregion = Of(Key.S);
	public static Keybind ChangeTag = Of(Key.T);
	public static Keybind ChangeLayer = Of(Key.L);
	public static Keybind ToggleMerge = Of(Key.G);
	public static Keybind ToggleWarpable = Of(Key.W);
	public static Keybind ToggleVisibility = Of(Key.H);
	public static Keybind ToggleBatMigrationBlockage = Of(Key.B);
	public static Keybind ChangeCreatures = Of(Key.C);
	public static Keybind ChangeAttractiveness = Of(Key.A);
	public static Keybind ChangeConditionals = Of(Key.D);
	public static Keybind EditRoom = Of(Key.R);
	public static Keybind MassConnectRooms = Of(Key.O, KeyModifiers.Shift);
	public static Keybind ShowHiddenReplaceRooms = Of(KeyModifiers.Alt);
	public static Keybind ShowShortcuts = Of(KeyModifiers.Shift);
	public static Keybind HighlightConnections = Of(KeyModifiers.Shift);
	public static Keybind DecrementSwap = Of(KeyModifiers.Shift);
	public static Keybind ForceDeleteSubregion = Of(KeyModifiers.Shift);
	public static Keybind DevAndCanon = Of(KeyModifiers.Alt);
	public static Keybind SoloLayer = Of(KeyModifiers.Shift);

	public static Keybind SetWaterLevel = Of(Key.W);
	public static Keybind TypeLeft = Of(Key.A);
	public static Keybind TypeRight = Of(Key.D);
	public static Keybind TypeUp = Of(Key.W);
	public static Keybind TypeDown = Of(Key.S);
	public static Keybind FloodFill = Of(Key.Q);
	public static Keybind AddCamera = Of(Key.C);
	public static Keybind Tab1 = Of(Key.Number1);
	public static Keybind Tab2 = Of(Key.Number2);
	public static Keybind Tab3 = Of(Key.Number3);
	public static Keybind SelectionMode = Of(Key.E, KeyModifiers.Shift);
	public static Keybind UnlockCameraAngles = Of(KeyModifiers.Shift);

	public readonly (Key key, KeyModifiers modifiers, KeyModifiers ignoreModifiers)[] inputs;

	public Keybind(IEnumerable<(Key, KeyModifiers, KeyModifiers)> inputs) {
		this.inputs = [.. inputs];
	}

	public static Keybind Of(Key key, KeyModifiers modifiers = 0, KeyModifiers ignoreModifiers = KeyModifiers.Super | KeyModifiers.Shift) {
		return new Keybind([ (key, modifiers, ignoreModifiers) ]);
	}

	public static Keybind Of(KeyModifiers key) {
		KeyModifiers ignore = KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Super;

		if (key == KeyModifiers.Shift)
			return Of(Key.ShiftLeft, KeyModifiers.Shift, ignore).Or(Key.ShiftRight, KeyModifiers.Shift, ignore);

		if (key == KeyModifiers.Alt)
			return Of(Key.AltLeft, KeyModifiers.Alt, ignore).Or(Key.AltRight, KeyModifiers.Alt, ignore);

		if (key == KeyModifiers.Control)
			return Of(Key.ControlLeft, KeyModifiers.Control, ignore).Or(Key.ControlRight, KeyModifiers.Control, ignore);

		if (key == KeyModifiers.Super)
			return Of(Key.SuperLeft, KeyModifiers.Super, ignore).Or(Key.SuperRight, KeyModifiers.Super, ignore);

		throw new NotImplementedException();
	}

	public Keybind Or(Key key, KeyModifiers modifiers = 0, KeyModifiers ignoreModifiers = KeyModifiers.Super | KeyModifiers.Shift) {
		return new Keybind([ ..this.inputs, (key, modifiers, ignoreModifiers) ]);
	}
}