using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using static _CarryPolicy.CarryPicker;

namespace _CarryPolicy;

public abstract class Dialog_ManageCarryPoliciesBase : Dialog_ManagePolicies<CarryPolicy>
{
	private const float EntryHeight = 40f;
	private const float CountWidth = 58f;

	private readonly CarryPicker picker = new();
	private Vector2 entriesScroll;
	private CarryPolicy lastSelectedPolicy;

	public override Vector2 InitialSize => new(Mathf.Min(UI.screenWidth - 24f, 1160f), Mathf.Min(UI.screenHeight - 24f, 760f));

	protected Dialog_ManageCarryPoliciesBase(CarryPolicy policy)
		: base(policy)
	{
	}

	public override void OnAcceptKeyPressed()
	{
		// WindowStack 在文本框之前处理回车。输入法确认和编辑数量时留给控件。
		if (GUI.GetNameOfFocusedControl().NullOrEmpty()) base.OnAcceptKeyPressed();
	}

	public override void OnCancelKeyPressed()
	{
		if (picker.Cancel()) Event.current.Use();
		else base.OnCancelKeyPressed();
	}

	protected override void DoContentsRect(Rect rect)
	{
		if (lastSelectedPolicy != SelectedPolicy)
		{
			lastSelectedPolicy = SelectedPolicy;
			entriesScroll = Vector2.zero;
			picker.Select(SelectedPolicy);
		}
		float width = Mathf.Min(455f, Mathf.Floor((rect.width - 12f) * 0.51f));
		DoCarryList(new Rect(rect.x, rect.y, width, rect.height));
		rect.xMin += width + 12f;
		picker.Draw(rect);
	}

	private static float UnitWidth(float width) => width < 400f ? 63f : 86f;

	private void DoCarryList(Rect rect)
	{
		Rect body = new(rect.x, rect.y + HeaderHeight, rect.width, rect.height - HeaderHeight - FooterHeight);
		Widgets.DrawMenuSection(body);
		Rect list = body.ContractedBy(1f);
		Rect view = new(0f, 0f, list.width, SelectedPolicy.Count * EntryHeight);
		Widgets.AdjustRectsForScrollView(body, ref list, ref view);
		float unit = UnitWidth(view.width);
		float countX = list.x + view.width - 30f - unit - CountWidth;
		Rect header = new(rect.x, rect.y, rect.width, HeaderHeight);
		Label(new Rect(list.x + 8f, rect.y, countX - list.x - 12f, HeaderHeight), "CarryNameColumnLabel".Translate(), TextAnchor.MiddleLeft, Color.white);
		Label(new Rect(countX, rect.y, CountWidth, HeaderHeight), "CarryCountColumnLabel".Translate(), TextAnchor.MiddleCenter, Color.white);
		Label(new Rect(countX + CountWidth + 6f, rect.y, unit, HeaderHeight), "CarryEstimateColumnLabel".Translate(), TextAnchor.MiddleLeft, Muted);
		TooltipHandler.TipRegion(header, "CarryCountDesc".Translate());

		if (SelectedPolicy.Count == 0)
		{
			Label(new Rect(list.x, list.center.y - 30f, list.width, 26f), "NoCarryEntries".Translate(), TextAnchor.MiddleCenter, Color.white);
			Label(new Rect(list.x, list.center.y, list.width, 26f), "CarryEmptyHint".Translate(), TextAnchor.MiddleCenter, Muted);
		}
		else
		{
			if (picker.ScrollToAdded)
			{
				entriesScroll.y = Mathf.Max(0f, view.height - list.height);
				picker.ScrollToAdded = false;
			}
			Widgets.BeginScrollView(list, ref entriesScroll, view);
			CarryPolicyEntry remove = null;
			for (int i = 0; i < SelectedPolicy.Count; i++)
			{
				Rect row = new(0f, i * EntryHeight, view.width, EntryHeight);
				if (picker.Editing(SelectedPolicy[i])) Widgets.DrawHighlightSelected(row);
				else if (i % 2 == 1) Widgets.DrawLightHighlight(row);
				if (DoEntry(row, SelectedPolicy[i])) remove = SelectedPolicy[i];
			}
			Widgets.EndScrollView();
			if (remove != null) picker.Remove(remove);
		}

		Rect clear = new(rect.x, rect.yMax - 32f, 100f, 32f);
		if (Widgets.ButtonText(clear, "ClearAllCarryEntries".Translate(), active: SelectedPolicy.Count > 0))
		{
			Find.WindowStack.Add(new Dialog_Confirm("CarryClearConfirm".Translate(SelectedPolicy.label),
				"ClearAllCarryEntries".Translate(), picker.Clear));
		}
		Label(new Rect(clear.xMax + 8f, clear.y, rect.width - clear.width - 10f, clear.height),
			"CarrySelectedCount".Translate(SelectedPolicy.Count), TextAnchor.MiddleRight, Muted);
	}

	private bool DoEntry(Rect row, CarryPolicyEntry entry)
	{
		Rect close = new(row.xMax - 24f, row.center.y - 9f, 18f, 18f);
		float unit = UnitWidth(row.width);
		Rect number = new(row.xMax - 30f - unit - CountWidth, row.center.y - 13f, CountWidth, 26f);
		Rect hint = new(number.xMax + 6f, row.y, unit - 5f, row.height);
		Rect name = new(row.x + 38f, row.y, number.x - row.x - 44f, row.height);
		if (entry.Target == null)
		{
			name.xMin = row.x + 8f;
			string missing = "CarryPolicyMissingThing".Translate(entry.unloadedCategoryName ?? entry.unloadedDefName ?? "?");
			Label(name, missing, TextAnchor.MiddleLeft, Color.grey);
			TooltipHandler.TipRegion(name, missing);
			Label(number, entry.count.ToString("0.##"), TextAnchor.MiddleCenter, Color.grey);
			Label(hint, "CarryPolicyMissingShort".Translate(), TextAnchor.MiddleLeft, Color.grey);
			return Widgets.ButtonImage(close, TexButton.CloseXSmall);
		}

		picker.DrawIcon(new Rect(row.x + 7f, row.center.y - 12f, 24f, 24f), entry.Target);
		if (entry.category != null)
		{
			var (scope, empty) = picker.Scope(entry);
			string text = "CarryFilter".Translate();
			string full = text + "  " + scope;
			// 数量变化时按钮的左边缘保持对齐，紧凑布局把种数放在提示中。
			bool compact = name.width < 216f;
			float width = compact ? 52f : 112f;
			Rect filter = new(name.xMax - width, row.center.y - 13f, width, 26f);
			name.xMax = filter.x - 4f;
			string label = CarryCatalog.AnyLabel(entry.category);
			Color color = empty ? EmptyScope : Accent;
			Label(name, label, TextAnchor.MiddleLeft, color);
			Widgets.DrawBoxSolidWithOutline(filter, new Color(0.15f, 0.22f, 0.25f), new Color(0.31f, 0.45f, 0.49f));
			Widgets.DrawHighlightIfMouseover(filter);
			Label(filter, compact || Text.CalcSize(full).x > width - 4f ? text : full, TextAnchor.MiddleCenter, color);
			TooltipHandler.TipRegion(new Rect(name.x, row.y, filter.xMax - name.x, row.height),
				(empty ? "CarryEmptyScopeTip" : "CarryScopeTip").Translate(label, scope));
			if (Widgets.ButtonInvisible(filter) || Widgets.ButtonInvisible(name)) picker.Edit(entry);
		}
		else
		{
			// 主菜单没有 Current.Game，不能调用原版信息卡。
			if (Current.Game != null)
			{
				name.xMax -= 23f;
				Widgets.InfoCardButton(new Rect(name.xMax + 2f, row.center.y - 9f, 18f, 18f), entry.thing);
			}
			string label = CarryCatalog.Label(entry.thing);
			Label(name, label, TextAnchor.MiddleLeft, Color.white);
			TooltipHandler.TipRegion(name, label);
		}
		if (entry.IsFood)
		{
			Widgets.TextFieldNumeric(number, ref entry.count, ref entry.countBuffer, 0f, 20f);
			string portions = "CarryPortions".Translate();
			int pieces = entry.category == null ? CarryPolicyUtility.BaselineTargetCount(entry) : 0;
			string estimate = entry.category != null ? portions : "CarryEstimatedPieces".Translate(pieces);
			if (Text.CalcSize(estimate).x <= hint.width)
			{
				Label(hint, estimate, TextAnchor.MiddleLeft, Muted);
			}
			else
			{
				hint.height = row.height / 2f;
				Label(hint, portions, TextAnchor.MiddleLeft, Muted);
				hint.y += hint.height;
				Label(hint, "≈ " + pieces, TextAnchor.MiddleLeft, Muted);
				hint.y = row.y;
				hint.height = row.height;
			}
		}
		else
		{
			int count = Mathf.Max(0, Mathf.RoundToInt(entry.count));
			Widgets.TextFieldNumeric(number, ref count, ref entry.countBuffer, 0f, 999f);
			entry.count = count;
			Label(hint, "CarryItemsShort".Translate(), TextAnchor.MiddleLeft, Muted);
		}
		TooltipHandler.TipRegion(hint, "CarryCountDesc".Translate());
		return Widgets.ButtonImage(close, TexButton.CloseXSmall);
	}
}

public class Dialog_ManageCarryPolicies : Dialog_ManageCarryPoliciesBase
{
	protected override string TitleKey => "CarryPolicyTitle";

	protected override string TipKey => "CarryPolicyTip";

	public Dialog_ManageCarryPolicies(CarryPolicy policy)
		: base(policy ?? CarryPolicyDatabase.Instance?.DefaultCarryPolicy())
	{
	}

	protected override CarryPolicy CreateNewPolicy()
	{
		return CarryPolicyDatabase.Instance.MakeNewPolicy();
	}

	protected override CarryPolicy GetDefaultPolicy()
	{
		return CarryPolicyDatabase.Instance.DefaultCarryPolicy();
	}

	protected override void SetDefaultPolicy(CarryPolicy policy)
	{
		CarryPolicyDatabase.Instance.SetDefault(policy);
	}

	protected override AcceptanceReport TryDeletePolicy(CarryPolicy policy)
	{
		return CarryPolicyDatabase.Instance.TryDelete(policy);
	}

	protected override List<CarryPolicy> GetPolicies()
	{
		return CarryPolicyDatabase.Instance.AllPolicies;
	}
}

public class Dialog_ManageDefaultCarryPolicies : Dialog_ManageCarryPoliciesBase
{
	protected override string TitleKey => "CrossSaveCarryPolicyTitle";

	protected override string TipKey => "CrossSaveCarryPolicyTip";

	public Dialog_ManageDefaultCarryPolicies()
		: base(CarryPolicyModHandle.Settings.DefaultCarryPolicy())
	{
	}

	public override void PreClose()
	{
		base.PreClose();
		CarryPolicyModHandle.Instance?.WriteSettings();
	}

	protected override CarryPolicy CreateNewPolicy()
	{
		return CarryPolicyModHandle.Settings.MakeNewPolicy();
	}

	protected override CarryPolicy GetDefaultPolicy()
	{
		return CarryPolicyModHandle.Settings.DefaultCarryPolicy();
	}

	protected override void SetDefaultPolicy(CarryPolicy policy)
	{
		CarryPolicyModHandle.Settings.SetDefault(policy);
	}

	protected override AcceptanceReport TryDeletePolicy(CarryPolicy policy)
	{
		return CarryPolicyModHandle.Settings.TryDelete(policy);
	}

	protected override List<CarryPolicy> GetPolicies()
	{
		return CarryPolicyModHandle.Settings.defaultPolicies;
	}
}
