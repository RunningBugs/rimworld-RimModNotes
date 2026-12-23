using System;
using RimWorld;
using Verse;

namespace _CarryPolicy;

// 一个条目是一个最低配额。单品沿用原来的目标件数，食物类别先合计营养，
// 到实际拿取/放下一叠时才按该物品的营养换算成整数，避免逐种向上取整。
internal readonly struct CarryQuota
{
	public readonly CarryPolicyEntry Entry;
	private readonly bool nutrition;
	private readonly double current;
	private readonly double target;

	public CarryQuota(CarryPolicyEntry entry, Pawn pawn)
	{
		Entry = entry;
		nutrition = entry.category != null && entry.IsFood;
		if (entry.thing != null)
		{
			target = CarryPolicyUtility.TargetCount(entry, pawn);
			current = pawn.inventory.Count(entry.thing);
			return;
		}

		target = nutrition
			? entry.count * CarryPolicyUtility.NutritionPerPortion(pawn)
			: Math.Round(entry.count);
		current = 0;
		foreach (Thing stack in pawn.inventory.innerContainer)
		{
			if (Counts(entry, stack))
			{
				current += stack.stackCount * UnitValue(stack.def, nutrition);
			}
		}
	}

	public static bool Counts(CarryPolicyEntry entry, Thing stack)
	{
		return entry.Matches(stack.def) && (entry.category == null || !entry.IsFood || !stack.IsNotFresh());
	}

	private static double UnitValue(ThingDef def, bool nutrition)
	{
		return nutrition ? CarryPolicyUtility.ItemNutrition(def) : 1d;
	}

	// 对齐营养计算精度，避免 0.9 与 18 × 0.05 的浮点误差导致来回搬运。
	private const double Epsilon = 0.00001d;

	public bool NeedsRestock => target - current > Epsilon;

	public int Wanted(ThingDef def)
	{
		return Math.Max(0, (int)Math.Ceiling((target - current - Epsilon) / UnitValue(def, nutrition)));
	}

	public bool NeedsFullMap(Pawn pawn)
	{
		if (Entry.thing != null)
		{
			return CarryPolicyUtility.NeedsFullMapRestock(Entry, pawn, (int)current);
		}
		return current <= 0 || (nutrition && current + 0.0001d < Math.Min(target, CarryPolicyUtility.NutritionPerPortion(pawn)) * 0.5d);
	}

	// 每次只卸一叠，后续调用会按剩余库存重算。单品、子类、父类同时命中时，
	// 只有移除后仍满足所有下限的部分可以拿走，同一批物品可以满足多个下限。
	public static int Removable(CarryPolicy policy, Pawn pawn, Thing stack, int limit)
	{
		if (policy == null || limit <= 0) return limit;
		foreach (CarryPolicyEntry entry in policy.entries)
		{
			if (entry == null || entry.count <= 0f || !Counts(entry, stack)) continue;
			var quota = new CarryQuota(entry, pawn);
			double extra = quota.current - quota.target;
			if (extra <= 0) return 0;
			int count = (int)Math.Floor((extra + Epsilon) / UnitValue(stack.def, quota.nutrition));
			if (count <= 0) return 0;
			limit = Math.Min(count, limit);
		}
		return limit;
	}
}
