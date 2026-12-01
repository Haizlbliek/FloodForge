using FloodForge.History;
using FloodForge.Popups;
using static FloodForge.World.VirtualConditions;

namespace FloodForge.World;

public class ConditionalPopup : Popup {
	public VirtualConditional virtualConditional;
	public Conditional[] conditionals;

	protected float scroll;
	protected float targetScroll;
	protected float maxScroll;

	public ConditionalPopup(params Conditional[] conditionals) {
		this.bounds = new Rect(-0.4f, -0.4f, 0.4f, 0.4f);
		Main.Scroll += this.Scroll;
		this.conditionals = conditionals;
		this.virtualConditional = VirtualConditional.CreateFromMatch(conditionals);
		this.virtualConditional.conditionalPopup = this;
	}

	public override void Draw() {
		base.Draw();

		if (this.collapsed)
			return;

		this.scroll += (this.targetScroll - this.scroll) * (1f - MathF.Pow(1f - Settings.PopupScrollSpeed, Program.Delta * 60f));

		float leftBound = this.bounds.x0 + 0.04f;
		float rightBound = this.bounds.x1 - 0.04f;
		float upperBound = this.bounds.y1 - 0.06f;

		Program.gl.Enable(EnableCap.ScissorTest);
		UI.ScissorRect(this.bounds.x0 + 0.01f, this.bounds.y0 + 0.01f, this.bounds.x1 - 0.01f, this.bounds.y1 - 0.055f);

		float yValue = upperBound + this.scroll;
		float buttonHeight = 0.05f;
		float buttonStride = buttonHeight + 0.01f;

		(int, int)? swapIndices = null;
		for (int i = 0; i < this.virtualConditional.conditions.Count; i++) {
			VirtualCondition condition = (this.virtualConditional.conditions[i] as VirtualCondition)!;
			Immediate.Color(Themes.Text);
			UI.font.Write($"{(condition.preProcessors.items.Count != 0 ? $"{condition.preProcessors} " : "")}{condition.timeline}", this.bounds.CenterX, yValue - buttonHeight * 0.5f, 0.03f, Font.Align.MiddleCenter);

			UVRect upButton = new(rightBound - buttonHeight * 2 - 0.01f, yValue - buttonHeight, rightBound - buttonHeight - 0.01f, yValue);
			if (UI.TextureButton(upButton.AtlasUV("ChevronUp"), new UI.TextureButtonMods() { disabled = i == 0 }))
				swapIndices = (i, i-1);
			UVRect downButton = new(rightBound - buttonHeight, yValue - buttonHeight, rightBound, yValue);
			if (UI.TextureButton(downButton.AtlasUV("ChevronDown"), new UI.TextureButtonMods() { disabled = i == this.virtualConditional.conditions.Count - 1 }))
				swapIndices = (i, i+1);

			yValue -= buttonStride;

			Rect timelineButtonRect = new(leftBound, yValue - buttonHeight, this.bounds.CenterX - 0.01f, yValue);
			if (UI.TextButton($"Edit Conditional", timelineButtonRect))
				condition.conditionPopup = (ConditionPopup)PopupManager.Add(new ConditionPopup([.. condition.GetAffectedConditions()]).SetButtons("", "EXCLUSIVE", "HIDE").Title("Editing timelines")).Translate(Mouse.Pos);

			Rect deleteButtonRect = new(this.bounds.CenterX + 0.01f, yValue - buttonHeight, rightBound, yValue);
			if (UI.TextButton($"Delete Condition", deleteButtonRect))
				PopupManager.Add(new ConfirmPopup("Delete condition?").SetButtons("Remove", "Keep").Okay(() => this.DeleteCondition(condition))).Translate(Mouse.Pos);

			yValue -= buttonStride;

			Immediate.Color(Themes.Border);
			UI.Line(leftBound, yValue - 0.01f, rightBound, yValue - 0.01f);

			yValue -= 0.02f;
		}

		if (swapIndices != null)
			this.SwapConditions(swapIndices.Value.Item1, swapIndices.Value.Item2);

		yValue -= 0.01f;

		Rect addNewButtonRect = new(leftBound, yValue - buttonHeight, rightBound, yValue);
		if (UI.TextButton("Add New Condition", addNewButtonRect))
			this.AddCondition();

		this.maxScroll = -(yValue - 0.09f - this.scroll);

		Program.gl.Disable(EnableCap.ScissorTest);
	}

	protected void DeleteCondition(VirtualCondition conditionToDelete) {
		conditionToDelete.conditionPopup?.Close();
		ConditionChange virtualChange = new(this.virtualConditional, false);
		virtualChange.AddCondition(conditionToDelete);
		List<ConditionChange> changes = [ virtualChange ];
		foreach (ReferencedCondition referencedCondition in conditionToDelete.references) {
			ConditionChange referenceChange = new(referencedCondition.parent, false);
			referenceChange.AddCondition(referencedCondition.condition);
			changes.Add(referenceChange);
		}
		WorldWindow.worldHistory.Apply(new MassChange(changes));
	}

	protected void AddCondition() {
		List<ConditionChange> changes = [];
		List<ReferencedCondition> references = [];
		foreach (Conditional parent in this.conditionals) {
			ConditionChange referenceChange = new(parent, true);
			Condition newCondition = new(new(), Timeline.All);
			referenceChange.AddCondition(newCondition);
			changes.Add(referenceChange);
			references.Add(new(parent, newCondition));
		}
		ConditionChange virtualChange = new(this.virtualConditional, true);
		virtualChange.AddCondition(new VirtualCondition(references, new(), Timeline.All));
		changes.Add(virtualChange);
		WorldWindow.worldHistory.Apply(new MassChange(changes));
	}

	protected void SwapConditions(int virtualIndexA, int virtualIndexB) {
		List<Change> changes = [new ListSwapChange<Condition>(this.virtualConditional.conditions, virtualIndexA, virtualIndexB)];
		Condition matchA = this.virtualConditional.conditions[virtualIndexA];
		Condition matchB = this.virtualConditional.conditions[virtualIndexB];
		bool direction = virtualIndexA < virtualIndexB;
		foreach (Conditional conditional in this.conditionals) {
			int trueIndexA = 0;
			for (; trueIndexA < conditional.conditions.Count; trueIndexA++)
				if (conditional.conditions[trueIndexA].Matches(matchA))
					break;
			int trueIndexB = 0;
			for (; trueIndexB < conditional.conditions.Count; trueIndexB++)
				if (conditional.conditions[trueIndexB].Matches(matchB))
					break;
			if (direction == trueIndexA < trueIndexB)
				changes.Add(new ListSwapChange<Condition>(conditional.conditions, trueIndexA, trueIndexB));
		}
		WorldWindow.worldHistory.Apply(new MassChange(changes));
	}

	protected void Scroll(float x, float y) {
		if (!this.isHovered || this.collapsed) return;

		this.targetScroll -= y * 0.1f;
		this.ClampScroll();
	}

	public override void Close() {
		Main.Scroll -= this.Scroll;
		Program.gl.Disable(EnableCap.ScissorTest);
		foreach (Condition condition in this.virtualConditional.conditions)
			condition.conditionPopup?.Close();
		this.virtualConditional.conditionalPopup = null;
		base.Close();
	}

	protected void ClampScroll() {
		float trueMaxScroll = this.maxScroll + this.bounds.y0;
		if (this.targetScroll >= trueMaxScroll) {
			this.targetScroll = trueMaxScroll;
			if (this.scroll >= trueMaxScroll - 0.03f)
				this.scroll = trueMaxScroll + 0.03f;
		}

		if (this.targetScroll < 0) {
			this.targetScroll = 0;
			if (this.scroll < 0.03f)
				this.scroll = -0.03f;
		}
	}
}