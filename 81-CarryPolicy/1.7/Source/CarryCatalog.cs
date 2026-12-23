using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace _CarryPolicy;

// 每个管理窗口一份索引。物品可能同时挂在多个分支，类别的种数和列表必须按 def 去重。
internal sealed class CarryCatalog
{
	public readonly List<ThingDef> Items;
	public readonly List<ThingCategoryDef> Categories;
	public readonly List<ThingCategoryDef> Common;
	public readonly List<ThingCategoryDef> Other;
	private readonly Dictionary<ThingCategoryDef, List<ThingDef>> members = new();

	public CarryCatalog()
	{
		Items = DefDatabase<ThingDef>.AllDefs.Where(CarryPolicyUtility.Selectable).OrderBy(d => d.label).ToList();
		var seen = new HashSet<ThingCategoryDef>();
		foreach (ThingDef item in Items)
		{
			if (item.thingCategories == null) continue;
			seen.Clear();
			foreach (ThingCategoryDef leaf in item.thingCategories)
			{
				for (var c = leaf; c != null && c != ThingCategoryDefOf.Root && seen.Add(c); c = c.parent)
				{
					if (c == ThingCategoryDefOf.Corpses || (CarryPolicyEntry.IsFoodCategory(c) && !item.IsNutritionGivingIngestible)) continue;
					if (!members.TryGetValue(c, out var list)) members[c] = list = new List<ThingDef>();
					list.Add(item);
				}
			}
		}
		Categories = members.Keys.OrderBy(c => c.label).ToList();
		Common = new[] { ThingCategoryDefOf.Foods, DefDatabase<ThingCategoryDef>.GetNamedSilentFail("FoodMeals"),
			ThingCategoryDefOf.Medicine, ThingCategoryDefOf.Drugs, ThingCategoryDefOf.Manufactured }
			.Where(c => c != null && members.ContainsKey(c)).ToList();
		Other = Categories.Where(c => (c.parent == ThingCategoryDefOf.Root || c.parent == null) && !Common.Contains(c)).ToList();
	}

	public List<ThingDef> Members(ThingCategoryDef category)
	{
		if (category == null) return Items;
		if (!members.TryGetValue(category, out var list)) members[category] = list = new List<ThingDef>();
		return list;
	}

	public static string Label(Def def)
	{
		return def.label.NullOrEmpty() ? def.defName : def.LabelCap.ToString();
	}

	public static string AnyLabel(ThingCategoryDef category)
	{
		if (category == ThingCategoryDefOf.Medicine) return "CarryAnyMedicine".Translate();
		if (category == ThingCategoryDefOf.Foods) return "CarryAnyFood".Translate();
		if (category == ThingCategoryDefOf.Manufactured) return "CarryAnyProduct".Translate();
		return "CarryAnyCategory".Translate(category.label.NullOrEmpty() ? category.defName : category.label);
	}

	public static bool Matches(QuickSearchFilter filter, Def def)
	{
		// 用字符串重载，主菜单编辑默认方案时没有 HiddenItemsManager。
		return !filter.Active || filter.Matches(def.label) || filter.Matches(def.defName)
			|| (def is ThingCategoryDef cat && filter.Matches(AnyLabel(cat))) || filter.Matches(def.modContentPack?.Name);
	}
}
