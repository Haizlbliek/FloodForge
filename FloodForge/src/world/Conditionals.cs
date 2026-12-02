namespace FloodForge.World;

public class Conditional {
	public ConditionalPopup? conditionalPopup;
	public List<Condition> conditions = [];

	public bool ShowsOnMap(string timeline = "") {
		bool anyConditionPassed = this.conditions.Count == 0;
		foreach (Condition condition in this.conditions) {
			if (condition.timeline.timelineType == TimelineType.Only) {
				if (condition.timeline.timelines.Contains(timeline))
					anyConditionPassed = true;
			}
			if (condition.timeline.timelineType == TimelineType.Except) {
				if (!condition.timeline.timelines.Contains(timeline))
					anyConditionPassed = true;
			}
		}
		return anyConditionPassed;
	}

	public bool CheckWorldTimelineVisibility() {
		if (WorldWindow.VisibleTimeline.timelineType == TimelineType.All || this.conditions.Count == 0)
			return true;
		if (WorldWindow.VisibleTimeline.timelineType == TimelineType.Only && WorldWindow.VisibleTimeline.timelines.Count == 0)
			return true;
		bool result = false;
		foreach (Condition condition in this.conditions) {
			if (condition.timeline.timelineType == TimelineType.Only) {
				// this: ONLY; world: ONLY;
				if (WorldWindow.VisibleTimeline.timelineType == TimelineType.Only) {	
					foreach (string timeline in condition.timeline.timelines)
						result |= WorldWindow.VisibleTimeline.timelines.Contains(timeline);
				}
				// this: ONLY; world: HIDE;
				else {
					foreach (string timeline in condition.timeline.timelines)
						result |= !WorldWindow.VisibleTimeline.timelines.Contains(timeline);
				}
			}
			else if (condition.timeline.timelineType == TimelineType.Except) {
				// this: HIDE; world: ONLY;
				if (WorldWindow.VisibleTimeline.timelineType == TimelineType.Only) {	
					bool foundAll = true;
					foreach (string timeline in WorldWindow.VisibleTimeline.timelines)
						foundAll &= condition.timeline.timelines.Contains(timeline);
					if (foundAll)
						result = false;
					else
						result = true;
				}
				// this: HIDE; world: HIDE;
				else
					result = true; // as with Timeline.OverlapsWith, this case should return false only if all other possible timelines are hidden. However, to account for modded timelines, we just set the result to true.
			}
		}
		return result;
	}

	public Conditional GetConditionalForTimeline(string timeline) {
		Conditional newConditional = new();
		foreach (Condition condition in this.conditions)
			if (condition.timeline.timelines.Contains(timeline))
				newConditional.conditions.Add(new Condition(condition.preProcessors, new(condition.timeline.timelineType, [timeline])));
		return newConditional;
	}

	// REVIEW - This logic is incomplete as far as I can tell.
	public bool CanOverlapWith(Timeline timeline) {
		if (timeline.timelineType == TimelineType.All || this.conditions.Count == 0)
			return true;
		bool anyNotExcluded = false;
		foreach (string entry in timeline.timelines) {
			if (!this.ShowsOnMap(entry))
				anyNotExcluded = true;
			else if (timeline.timelineType == TimelineType.Only)
				return true;
		}
		return anyNotExcluded;
	}
}

public class Condition {
	public virtual PreProcessors preProcessors { get; set; }
	public virtual Timeline timeline { get; set; }
	public ConditionPopup? conditionPopup;

	public Condition(PreProcessors preProcessors, Timeline timeline) {
		this.preProcessors = preProcessors;
		this.timeline = timeline;
	}

	public override string ToString() => (this.preProcessors.items.Count != 0 ? $"{this.preProcessors}" : "") + this.timeline;

	public bool Matches(Condition compare) => compare.preProcessors.Match(this.preProcessors) && compare.timeline.Match(this.timeline);
}

public class PreProcessors {
	public List<string> items = [];

	public PreProcessors() { }

	public PreProcessors(IEnumerable<string> items) {
		this.items = [.. items];
	}

	public override string ToString() => ToString([.. this.items]);

	public static string ToString(string[] items) {
		if (items == null)
			throw new NullReferenceException("Could not convert null preProcessorConditions to string");
		string preProcessors = string.Join(',', items);
		if (preProcessors != "")
			preProcessors = $"{{{preProcessors}}}";
		return preProcessors;
	}

	public bool Match(PreProcessors compare) {
		foreach (string thisItem in this.items)
			if (!compare.items.Contains(thisItem))
				return false;
		foreach (string compareItem in compare.items)
			if (!this.items.Contains(compareItem))
				return false;
		return true;
	}
}

public class Timeline {
	public TimelineType timelineType;
	public HashSet<string> timelines;

	public Timeline() {
		this.timelineType = TimelineType.All;
		this.timelines = new(StringComparer.InvariantCultureIgnoreCase);
	}

	public Timeline(Timeline timeline) {
		this.timelineType = timeline.timelineType;
		this.timelines = new(timeline.timelines, StringComparer.InvariantCultureIgnoreCase);
	}

	public Timeline(TimelineType type, HashSet<string> timelines) {
		this.timelineType = type;
		this.timelines = new(timelines, StringComparer.InvariantCultureIgnoreCase);
	}

	public static Timeline All => new Timeline(TimelineType.All, []);

	public bool Match(Timeline other) {
		if (this.timelineType != other.timelineType)
			return false;
		if (this.timelineType == TimelineType.All)
			return true;

		return this.timelines.SetEquals(other.timelines);
	}

	public override string ToString() {
		if (this.timelineType == TimelineType.All)
			return "ALL";
		bool first = true;
		string timelineText = "";
		foreach (string timelineEntry in this.timelines) {
			timelineText += (first ? "" : ",") + timelineEntry;
			first = false;
		}
		if (this.timelineType == TimelineType.Except)
			timelineText = "X-" + timelineText;
		return timelineText;
	}

	public Timeline And(Timeline timeline) {
		if (this.timelineType == TimelineType.All)
			return new(timeline);
		if (timeline.timelineType == TimelineType.All)
			return new(this);
		if (this.timelineType == TimelineType.Only) {
			if (timeline.timelineType == TimelineType.Only) {
				Timeline newTimeline = new(TimelineType.Only, []);
				foreach (string line in timeline.timelines)
					if (this.timelines.Contains(line))
						newTimeline.timelines.Add(line);
				return newTimeline;
			}
			if (timeline.timelineType == TimelineType.Except) {
				Timeline newTimeline = new(TimelineType.Only, [.. this.timelines]);
				foreach (string line in timeline.timelines)
					newTimeline.timelines.Remove(line);
				return newTimeline;
			}
		}
		if (this.timelineType == TimelineType.Except) {
			if (timeline.timelineType == TimelineType.Only) {
				Timeline newTimeline = new(TimelineType.Only, [.. timeline.timelines]);
				foreach (string line in this.timelines)
					newTimeline.timelines.Remove(line);
				return newTimeline;
			}
			if (timeline.timelineType == TimelineType.Except) {
				Timeline newTimeline = new(TimelineType.Except, [.. this.timelines]);
				foreach (string line in timeline.timelines)
					newTimeline.timelines.Add(line);
				return newTimeline;
			}
		}
		return new(this);
	}

	public Timeline Inverted() {
		Timeline result = new();
		if (this.timelineType == TimelineType.All) {
			result.timelines = [];
			result.timelineType = TimelineType.Only;
		}
		else {
			result.timelines = [.. this.timelines];
			result.timelineType = this.timelineType == TimelineType.Only ? TimelineType.Except : TimelineType.Only;
		}

		return result;
	}

	public bool OverlapsWith(Timeline timeline) => this.OverlapsWith(timeline.timelineType, timeline.timelines);

	public bool OverlapsWith(string timeline) => this.OverlapsWith(TimelineType.Only, [timeline]);

	public bool OverlapsWith(TimelineType timelineType, HashSet<string> timelines) {
		if (this.timelineType == TimelineType.All || timelineType == TimelineType.All)
			return true;
		switch (this.timelineType) {
			case TimelineType.Except:
				switch (timelineType) {
					case TimelineType.Except:
						return true;
					case TimelineType.Only:
						foreach (string timelineEntry in timelines)
							if (!this.timelines.Contains(timelineEntry))
								return true;
						return false;
				}
				break;
			case TimelineType.Only:
				switch (timelineType) {
					case TimelineType.Except:
						foreach (string timelineEntry in this.timelines)
							if (!timelines.Contains(timelineEntry))
								return true;
						return false;
					case TimelineType.Only:
						foreach (string timelineEntry in this.timelines)
							if (timelines.Contains(timelineEntry))
								return true;
						return false;
				}
				break;
		}
		return false;
	}

	public bool IsNone() => this.timelineType == TimelineType.Only && this.timelines.Count == 0;

	public bool IsNeutral() => this.timelineType == TimelineType.All || (this.timelineType == TimelineType.Except && this.timelines.Count == 0);
}

public enum TimelineType {
	All,
	Only,
	Except
}

public static class VirtualConditions {
	public class VirtualConditional : Conditional {
		public static VirtualConditional CreateFromMatch(params Conditional[] conditionals) {
			VirtualConditional virtualConditional = new();
			for (int i = 0; i < conditionals.Length; i++) {
				Conditional conditional = conditionals[i];
				if (i == 0) {
					conditional.conditions.ForEach(c => virtualConditional.conditions.Add(new VirtualCondition([new(conditional, c)], new([.. c.preProcessors.items]), new(c.timeline))));
					continue;
				}
				for (int j = 0; j < virtualConditional.conditions.Count;) {
					bool success = false;
					foreach (Condition condition in conditional.conditions) {
						if (condition.Matches(virtualConditional.conditions[j])) {
							success = true;
							(virtualConditional.conditions[j] as VirtualCondition)!.references.Add(new(conditional, condition));
						}
					}
					if (!success) {
						virtualConditional.conditions.RemoveAt(j);
						continue;
					}
					j++;
				}
			}
			return virtualConditional;
		}
	}

	public class VirtualCondition(List<ReferencedCondition> references, PreProcessors preProcessors, Timeline timeline) : Condition(preProcessors, timeline) {
		public List<ReferencedCondition> references = references;
		
		public IEnumerable<Condition> GetAffectedConditions() {
			List<Condition> result = [this];
			this.references.ForEach(result.Add);
			return result;
		}
	}

	public class ReferencedCondition(Conditional parent, Condition condition) : Condition(condition.preProcessors, condition.timeline) {
		public override PreProcessors preProcessors { get => this.condition.preProcessors; set => this.condition.preProcessors = value; }
		public override Timeline timeline { get => this.condition.timeline; set => this.condition.timeline = value; }
		public Conditional parent = parent;
		public Condition condition = condition;
	}
}