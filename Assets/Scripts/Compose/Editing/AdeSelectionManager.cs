using System.Collections;
using System.Collections.Generic;
using Arcade.Compose.Command;
using Arcade.Compose.MarkingMenu;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using Arcade.Util.UnityExtension;
using UnityEngine;

namespace Arcade.Compose
{
	public interface INoteSelectEvent
	{
		void OnNoteSelect(ArcNote note);
		void OnNoteDeselect(ArcNote note);
		void OnNoteDeselectAll();
	}
	public interface IBatchNoteSelectEvent : INoteSelectEvent
	{
		void OnNotesSelected();
	}
	public class AdeSelectionManager : MonoBehaviour
	{
		public static AdeSelectionManager Instance { get; private set; }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetStaticState() => Instance = null;

		[System.NonSerialized]
		public List<ArcNote> SelectedNotes = new List<ArcNote>();
        internal uint SelectionVersion { get; private set; }

		public List<INoteSelectEvent> NoteEventListeners = new List<INoteSelectEvent>();

		private void Awake()
		{
			Instance = this;
		}
		private void Start()
		{
			ArcGameplayManager.Instance.OnChartLoad.AddListener(this.DeselectAllNotes);
		}
		private void OnDestroy()
		{
			ArcGameplayManager.Instance.OnChartLoad.RemoveListener(this.DeselectAllNotes);
		}

		public void RangeSelectNote(float from, float to)
		{
			float start = Mathf.Min(from, to);
			float end = Mathf.Max(from, to);
			var batch = new RangeSelection(this);
			foreach (var slide in ArcSlideManager.Instance.Slides)
				if (slide.Timing >= start && slide.EndTiming <= end) batch.Add(slide);
			foreach (var tap in ArcTapNoteManager.Instance.Taps)
			{
				if (tap.Timing >= start && tap.Timing <= end)
				{
					batch.Add(tap);
				}
			}
			foreach (var hold in ArcHoldNoteManager.Instance.Holds)
			{
				if (hold.Timing >= start && hold.EndTiming <= end)
				{
					batch.Add(hold);
				}
			}
			foreach (var arc in ArcArcManager.Instance.Arcs)
			{
				if (arc.Timing >= start && arc.EndTiming <= end)
				{
					batch.Add(arc);
				}
				if (arc.Timing <= end && arc.EndTiming >= start)
				{
					foreach (var arctap in arc.ArcTaps)
					{
						if (arctap.Timing >= start && arctap.Timing <= end)
						{
							batch.Add(arctap);
						}
						if (arctap.Arc.EndTiming - arctap.Arc.Timing == 1)
						{
							batch.Add(arctap.Arc);
						}
					}
				}
			}
			batch.Finish();
		}
		public void SelectIntersectingRange(int from, int to, Rect region)
		{
			var batch = new RangeSelection(this);
			void SelectIfIntersecting(ArcNote note)
			{
				if (Editing.AdeSelectionVolume.Intersects(note, from, to, region)) batch.Add(note);
			}
			foreach (var note in ArcTapNoteManager.Instance.Taps) SelectIfIntersecting(note);
			foreach (var note in ArcHoldNoteManager.Instance.Holds) SelectIfIntersecting(note);
			foreach (var note in ArcSlideManager.Instance.Slides) SelectIfIntersecting(note);
			foreach (var arc in ArcArcManager.Instance.Arcs)
			{
				SelectIfIntersecting(arc);
				foreach (var tap in arc.ArcTaps) SelectIfIntersecting(tap);
			}
			batch.Finish();
		}

		private sealed class RangeSelection
		{
			private readonly AdeSelectionManager owner;
			private readonly HashSet<ArcNote> membership;
			private readonly int initialCount;
			private readonly bool hasIndividualListeners;
			private IHasTimingGroup lastGrouped;

			public RangeSelection(AdeSelectionManager owner)
			{
				this.owner = owner;
				initialCount = owner.SelectedNotes.Count;
				membership = new HashSet<ArcNote>(owner.SelectedNotes);
				hasIndividualListeners = owner.NoteEventListeners.Exists(listener => !(listener is IBatchNoteSelectEvent));
			}

			public void Add(ArcNote note)
			{
				note.Selected = true;
				if (!membership.Add(note)) return;
				owner.SelectedNotes.Add(note);
				owner.SelectionVersion++;
				if (TimingGroupOwner(note) is IHasTimingGroup grouped)
				{
					lastGrouped = grouped;
					if (hasIndividualListeners) FollowGroup(grouped);
				}
				if (hasIndividualListeners)
					foreach (var listener in owner.NoteEventListeners)
						if (!(listener is IBatchNoteSelectEvent)) listener.OnNoteSelect(note);
			}

			public void Finish()
			{
				if (owner.SelectedNotes.Count == initialCount) return;
				if (!hasIndividualListeners && lastGrouped != null) FollowGroup(lastGrouped);
				foreach (var listener in owner.NoteEventListeners)
					if (listener is IBatchNoteSelectEvent batch) batch.OnNotesSelected();
			}
		}

        internal static ArcNote TimingGroupOwner(ArcNote note) => note is ArcArcTap tap ? tap.Arc : note;

		public void SelectNote(ArcNote note)
		{
			note.Selected = true;
			if (SelectedNotes.Contains(note)) return;
			SelectedNotes.Add(note);
			SelectionVersion++;
			if (TimingGroupOwner(note) is IHasTimingGroup grouped) FollowGroup(grouped);
			foreach (var listener in NoteEventListeners) listener.OnNoteSelect(note);
		}

		private static void FollowGroup(IHasTimingGroup grouped)
		{
			var timing = Editing.AdeTimingEditor.Instance;
			if (!timing) return;
			if (timing.currentTimingGroup != grouped.TimingGroup) timing.SetCurrentTimingGroup(grouped.TimingGroup);
			if (AdeChartToolsPanel.Instance) AdeChartToolsPanel.Instance.RevealCurrentGroup();
		}
		public void DeselectNote(ArcNote note)
		{
			note.Selected = false;
			if (SelectedNotes.Remove(note))
			{
                SelectionVersion++;
				foreach (var l in NoteEventListeners) l.OnNoteDeselect(note);
			}
		}
		public void DeselectAllNotes()
		{
			foreach (var note in SelectedNotes) note.Selected = false;
			if (SelectedNotes.Count > 0) SelectionVersion++;
			SelectedNotes.Clear();
			foreach (var l in NoteEventListeners) l.OnNoteDeselectAll();
		}
		public void DeleteSelectedNotes()
		{
			List<ICommand> deleteCommands = new List<ICommand>();
			foreach (var s in SelectedNotesWithSingleArcTapHosts())
			{
				if (s is ArcArcTap arcTap) deleteCommands.Add(new RemoveArcTapCommand(arcTap.Arc, arcTap));
				else deleteCommands.Add(new RemoveArcEventCommand(s));
			}
			if (deleteCommands.Count != 0) AdeCommandManager.Instance.Add(new BatchCommand(deleteCommands.ToArray(), "删除"));
			if (SelectedNotes.Count > 0) SelectionVersion++;
			SelectedNotes.Clear();
		}
		// A single ArcTap's 1ms void arc only exists to hold it, so it follows once all its ArcTaps are selected.
		internal ArcNote[] SelectedNotesWithSingleArcTapHosts()
		{
			var notes = new List<ArcNote>(SelectedNotes);
			foreach (var note in SelectedNotes)
				if (note is ArcArcTap arcTap && IsSingleArcTapHost(arcTap.Arc) && !notes.Contains(arcTap.Arc)
					&& arcTap.Arc.ArcTaps.TrueForAll(tap => SelectedNotes.Contains(tap)))
					notes.Add(arcTap.Arc);
			return notes.ToArray();
		}
		internal static bool IsSingleArcTapHost(ArcArc arc)
		{
			return arc != null && arc.IsVoid && arc.EndTiming - arc.Timing == 1
				&& arc.XStart == arc.XEnd && arc.YStart == arc.YEnd;
		}
	}
}
