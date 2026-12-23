using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace _CarryPolicy;

// 右栏分为浏览和编辑范围两种操作。浏览时勾选直接增删清单条目；
// 编辑范围时只改变一个类别的例外，不能意外生成一长串单品条目。
internal sealed class CarryPicker
{
	public const float HeaderHeight = 34f;
	public const float FooterHeight = 40f;
	private const float RowHeight = 36f;
	public static readonly Color Accent = new(0.61f, 0.85f, 0.89f);
	public static readonly Color Muted = new(0.72f, 0.75f, 0.77f);
	public static readonly Color EmptyScope = new(1f, 0.74f, 0.42f);
	private static readonly Color Selection = new(0.17f, 0.38f, 0.42f, 0.52f);
	private static readonly Color Section = new(0.075f, 0.095f, 0.11f, 0.85f);

	private readonly CarryCatalog catalog = new();
	private readonly QuickSearchWidget search = new() { maxSearchTextLength = 80 };
	private readonly Stack<(ThingCategoryDef category, CarryPolicyEntry editor, string query, Vector2 scroll)> history = new();
	private readonly List<(string label, Def target)> rows = new();
	private readonly List<ThingDef> visibleItems = new();
	private readonly Dictionary<Def, CarryPolicyEntry> removed = new();
	private CarryPolicy policy;
	private ThingCategoryDef folder;
	private CarryPolicyEntry editing;
	private Vector2 scroll;
	private bool dirty = true;

	public bool ScrollToAdded { get; set; }

	public void Select(CarryPolicy selected)
	{
		if (policy == selected) return;
		policy = selected;
		removed.Clear();
		history.Clear();
		editing = null;
		ScrollToAdded = false;
		Show(null);
	}

	private void Show(ThingCategoryDef category, string query = "", Vector2 position = default)
	{
		UI.UnfocusCurrentControl();
		folder = category;
		search.filter.Text = query;
		scroll = position;
		dirty = true;
	}

	private void Open(ThingCategoryDef category, CarryPolicyEntry editor = null)
	{
		history.Push((folder, editing, search.filter.Text, scroll));
		editing = editor;
		Show(category, category == ThingCategoryDefOf.Root ? search.filter.Text : "");
	}

	private void Back()
	{
		var previous = history.Pop();
		editing = previous.editor;
		Show(previous.category, previous.query, previous.scroll);
	}

	private void FinishEditing()
	{
		while (editing != null) Back();
	}

	public bool Cancel()
	{
		if (search.filter.Active || search.CurrentlyFocused())
		{
			search.Reset();
			search.Unfocus();
			ResetSearchResults();
			return true;
		}
		if (history.Count == 0) return false;
		Back();
		return true;
	}

	public void Edit(CarryPolicyEntry entry)
	{
		FinishEditing();
		Open(entry.category, entry);
	}

	public bool Editing(CarryPolicyEntry entry) => editing == entry;

	public void Remove(CarryPolicyEntry entry)
	{
		UI.UnfocusCurrentControl();
		if (editing == entry) FinishEditing();
		if (entry.Target != null) removed[entry.Target] = entry;
		policy.entries.Remove(entry);
	}

	public void Clear()
	{
		UI.UnfocusCurrentControl();
		FinishEditing();
		policy.entries.Clear();
		removed.Clear();
	}

	private CarryPolicyEntry FindEntry(Def def)
	{
		foreach (var entry in policy.entries)
		{
			if (entry.Target == def) return entry;
		}
		return null;
	}

	private void Toggle(Def def, CarryPolicyEntry entry)
	{
		if (entry != null)
		{
			Remove(entry);
			return;
		}
		UI.UnfocusCurrentControl();
		// 在同一方案中取消后重新勾上，恢复之前调好的数量和筛选范围。
		if (!removed.TryGetValue(def, out var added))
		{
			added = new CarryPolicyEntry { thing = def as ThingDef, category = def as ThingCategoryDef, count = 1f };
		}
		policy.entries.Add(added);
		ScrollToAdded = true;
	}

	private void Allow(IEnumerable<ThingDef> defs, bool allowed)
	{
		foreach (ThingDef item in defs)
		{
			if (allowed) editing.excluded?.Remove(item.defName);
			else (editing.excluded ??= new HashSet<string>()).Add(item.defName);
		}
	}

	private void ResetSearchResults()
	{
		scroll = Vector2.zero;
		dirty = true;
	}

	private void AddCategories(string heading, IEnumerable<ThingCategoryDef> categories)
	{
		bool first = true;
		foreach (var cat in categories)
		{
			if (!CarryCatalog.Matches(search.filter, cat)) continue;
			if (first) rows.Add((heading.Translate(), null));
			first = false;
			rows.Add((CarryCatalog.Label(cat), cat));
		}
	}

	private void BuildRows()
	{
		rows.Clear();
		visibleItems.Clear();
		var filter = search.filter;
		bool home = folder == null;
		bool allItems = folder == ThingCategoryDefOf.Root;
		if (home && !filter.Active)
		{
			AddCategories("CarryCommonCategories", catalog.Common);
			AddCategories("CarryOtherCategories", catalog.Other);
		}
		else
		{
			if (home)
			{
				AddCategories("CarryCategoryResults", catalog.Categories);
			}
			else if (!allItems && !filter.Active)
			{
				if (editing == null) rows.Add((CarryCatalog.AnyLabel(folder), folder));
				AddCategories("CarryChildCategories", catalog.Categories.Where(c => c.parent == folder));
			}
			foreach (ThingDef item in catalog.Members(allItems ? null : folder))
			{
				if (CarryCatalog.Matches(filter, item)) visibleItems.Add(item);
			}
			if (visibleItems.Count > 0)
			{
				string key = editing == null ? "CarryIndividualItems" : "CarryIncludedItems";
				rows.Add((key.Translate(visibleItems.Count), null));
				foreach (var item in visibleItems) rows.Add((CarryCatalog.Label(item), item));
			}
		}
		search.noResultsMatched = filter.Active && rows.Count == 0;
		dirty = false;
	}

	public (string text, bool empty) Scope(CarryPolicyEntry entry, ThingCategoryDef within = null)
	{
		var members = catalog.Members(within ?? entry.category);
		int included = AllowedCount(entry, members);
		return (included + "/" + members.Count, included == 0);
	}

	private static int AllowedCount(CarryPolicyEntry entry, List<ThingDef> members)
	{
		if (entry.excluded.NullOrEmpty()) return members.Count;
		int count = 0;
		foreach (var def in members)
		{
			if (!entry.excluded.Contains(def.defName)) count++;
		}
		return count;
	}

	public void DrawIcon(Rect rect, Def def)
	{
		if (def is ThingDef item)
		{
			Widgets.ThingIcon(rect, item);
		}
		else if (def is ThingCategoryDef cat)
		{
			if (cat.icon != null && cat.icon != BaseContent.BadTex)
			{
				GUI.DrawTexture(rect, cat.icon, ScaleMode.ScaleToFit);
			}
			else if (catalog.Members(cat).Count > 0)
			{
				Widgets.ThingIcon(rect, catalog.Members(cat)[0]);
			}
		}
	}

	public static void Label(Rect rect, string text, TextAnchor anchor, Color color)
	{
		using (new TextBlock(null, anchor, false, color))
		{
			if (Text.CalcSize(text).x <= rect.width) Widgets.Label(rect, text);
			else Widgets.LabelEllipses(rect, text);
		}
	}

	public void Draw(Rect rect)
	{
		Rect bar = new(rect.x, rect.y + 3f, rect.width, 26f);
		if (history.Count > 0)
		{
			Rect back = new(bar.x, bar.y, 65f, bar.height);
			if (Widgets.ButtonText(back, "CarryBack".Translate())) Back();
			bar.xMin += 70f;
		}
		search.OnGUI(bar, ResetSearchResults);
		if (!search.filter.Active && !search.CurrentlyFocused())
		{
			var placeholder = bar;
			placeholder.xMin += 32f;
			Label(placeholder, (folder == null ? "CarrySearchAll" : "CarrySearchWithin").Translate(), TextAnchor.MiddleLeft, Muted);
		}
		if (dirty) BuildRows();
		Rect body = new(rect.x, rect.y + HeaderHeight, rect.width, rect.height - HeaderHeight - FooterHeight);
		Widgets.DrawMenuSection(body);
		Rect list = body.ContractedBy(1f);
		if (editing != null)
		{
			Rect header = new(list.x, list.y, list.width, RowHeight);
			Widgets.DrawBoxSolid(header, Selection);
			string title = "CarryEditingScope".Translate(CarryCatalog.AnyLabel(editing.category));
			if (folder != editing.category) title += "  /  " + CarryCatalog.Label(folder);
			Label(new Rect(header.x + 10f, header.y, header.width - 110f, header.height), title, TextAnchor.MiddleLeft, Accent);
			TooltipHandler.TipRegion(header, title);
			var (scope, empty) = Scope(editing, folder);
			Label(new Rect(header.xMax - 95f, header.y, 84f, header.height), scope, TextAnchor.MiddleRight, empty ? EmptyScope : Color.white);
			list.yMin += RowHeight;
		}
		else if (folder != null && search.filter.Active && folder != ThingCategoryDefOf.Root)
		{
			Label(new Rect(list.x + 10f, list.y, list.width - 20f, RowHeight), CarryCatalog.Label(folder), TextAnchor.MiddleLeft, Accent);
			list.yMin += RowHeight;
		}
		if (rows.Count == 0)
		{
			Label(list, "CarryNoResults".Translate(), TextAnchor.MiddleCenter, Muted);
		}
		else
		{
			Rect view = new(0f, 0f, list.width, rows.Count * RowHeight);
			Widgets.AdjustRectsForScrollView(body, ref list, ref view);
			Widgets.BeginScrollView(list, ref scroll, view);
			int first = Mathf.Max(0, Mathf.FloorToInt(scroll.y / RowHeight));
			int end = Mathf.Min(rows.Count, Mathf.CeilToInt((scroll.y + list.height) / RowHeight));
			for (int i = first; i < end; i++)
			{
				var row = new Rect(0f, i * RowHeight, view.width, RowHeight);
				if (DrawRow(row, i)) break;
			}
			Widgets.EndScrollView();
		}
		DrawFooter(new Rect(rect.x, rect.yMax - 32f, rect.width, 32f));
	}

	// 选中状态不用原版红叉，未选时只画空框。半选表示筛选范围有例外。
	private static void DrawCheck(Rect box, bool active, bool partial)
	{
		Widgets.DrawBoxSolidWithOutline(box, new Color(0.08f, 0.1f, 0.11f), active || partial ? Accent : new Color(0.48f, 0.52f, 0.54f));
		if (partial)
		{
			Widgets.DrawBoxSolid(new Rect(box.x + 4f, box.center.y - 1f, box.width - 8f, 3f), Accent);
		}
		else if (active)
		{
			GUI.DrawTexture(box.ContractedBy(1f), Widgets.CheckboxOnTex);
		}
	}

	// 返回 true 表示导航到了另一个页面，本帧不再处理旧页面上的行。
	private bool DrawRow(Rect rect, int index)
	{
		var (label, target) = rows[index];
		if (target == null)
		{
			Widgets.DrawBoxSolid(rect, Section);
			Label(new Rect(rect.x + 10f, rect.y, rect.width - 20f, rect.height), label, TextAnchor.MiddleLeft, Accent);
			return false;
		}

		var cat = target as ThingCategoryDef;
		var entry = editing == null ? FindEntry(target) : editing;
		List<ThingDef> members = cat == null ? null : catalog.Members(cat);
		bool active = entry != null;
		bool partial = false;
		int included = members?.Count ?? 0;
		if (cat != null && active)
		{
			included = AllowedCount(entry, members);
			active = editing == null || included > 0;
			partial = active && included != members.Count;
		}
		else if (editing != null)
		{
			active = editing.excluded?.Contains(target.defName) != true;
		}

		if (active)
		{
			Widgets.DrawBoxSolid(rect, Selection);
			Widgets.DrawBoxSolid(new Rect(rect.x, rect.y, 3f, rect.height), Accent);
		}
		else if (index % 2 == 1) Widgets.DrawLightHighlight(rect);
		bool canOpen = cat != null && cat != folder;
		Rect click = rect;
		if (cat != null)
		{
			Rect drill = new(rect.xMax - 99f, rect.y, 99f, rect.height);
			if (canOpen)
			{
				click.xMax = drill.x;
				Widgets.DrawHighlightIfMouseover(drill);
				GUI.DrawTexture(new Rect(drill.xMax - 24f, rect.center.y - 8f, 16f, 16f), TexUI.ArrowTexRight);
				TooltipHandler.TipRegion(drill, (editing == null ? "CarryBrowseItems" : "CarryBrowseFilter").Translate(label));
				if (Widgets.ButtonInvisible(drill))
				{
					Open(cat, editing);
					return true;
				}
			}
			drill.xMax -= canOpen ? 29f : 10f;
			string total = partial ? included + "/" + members.Count : "CarryTypeCount".Translate(members.Count);
			Label(drill, total, TextAnchor.MiddleRight, partial && included == 0 ? EmptyScope : canOpen ? Accent : Muted);
		}
		Widgets.DrawHighlightIfMouseover(click);
		DrawCheck(new Rect(rect.x + 10f, rect.center.y - 9f, 18f, 18f), active, partial);
		DrawIcon(new Rect(rect.x + 38f, rect.center.y - 12f, 24f, 24f), target);
		var name = new Rect(rect.x + 71f, rect.y, rect.width - 81f - (cat != null ? 94f : 0f), rect.height);
		Label(name, label, TextAnchor.MiddleLeft, Color.white);
		if (Mouse.IsOver(click))
		{
			string tip = label;
			if (cat != null) tip += "\n" + (editing == null ? "CarryCategoryTip" : "CarrySubgroupTip").Translate();
			else if (target.modContentPack != null) tip += "\n" + target.modContentPack.Name;
			TooltipHandler.TipRegion(click, tip);
		}
		if (!Widgets.ButtonInvisible(click)) return false;

		bool include = !active || (editing != null && partial);
		(include ? SoundDefOf.Checkbox_TurnedOn : SoundDefOf.Checkbox_TurnedOff).PlayOneShotOnCamera();
		if (editing == null) Toggle(target, entry);
		else if (members != null) Allow(members, include);
		else Allow(new[] { (ThingDef)target }, include);
		return false;
	}

	private void DrawFooter(Rect rect)
	{
		if (editing != null)
		{
			float width = Mathf.Min(104f, (rect.width - 14f) / 3f);
			Rect all = new(rect.x, rect.y, width, rect.height);
			Rect none = new(all.xMax + 6f, rect.y, width, rect.height);
			if (Widgets.ButtonText(all, "CarrySelectAll".Translate(), active: visibleItems.Count > 0)) Allow(visibleItems, true);
			if (Widgets.ButtonText(none, "CarrySelectNone".Translate(), active: visibleItems.Count > 0)) Allow(visibleItems, false);
			TooltipHandler.TipRegion(all, "CarryFilterBulkTip".Translate());
			TooltipHandler.TipRegion(none, "CarryFilterBulkTip".Translate());
			if (Widgets.ButtonText(new Rect(rect.xMax - width, rect.y, width, rect.height), "CarryDone".Translate())) FinishEditing();
			return;
		}
		bool home = folder == null;
		var browse = new Rect(rect.x, rect.y, 120f, rect.height);
		if (Widgets.ButtonText(browse, (home ? "CarryShowItems" : "CarryShowHome").Translate()))
		{
			if (home) Open(ThingCategoryDefOf.Root);
			else
			{
				history.Clear();
				Show(null);
			}
		}
		rect.xMin = browse.xMax + 8f;
		Label(rect, (home && !search.filter.Active ? "CarryBrowseHint" : "CarryLiveHint").Translate(), TextAnchor.MiddleRight, Muted);
	}
}
