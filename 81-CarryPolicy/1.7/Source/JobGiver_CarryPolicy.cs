using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace _CarryPolicy;

public class JobGiver_CarryPolicy : ThinkNode_JobGiver
{
	// 自带节流，不共用 mindState.nextInventoryStockTick（那会和原版医药库存补货互相推迟）
	// 表存在 CarryPolicyDatabase（GameComponent）里：每局新实例，读档/开新档天然重置；
	// 不要改成 static——static 会跨存档存活，老档的大 tick 值会让新档长期不补货
	private const int CheckIntervalMin = 2500;

	private const int CheckIntervalMax = 5000;

	// 无缺口时的短间隔：该路径只数背包件数、不做任何寻路，开销可忽略，
	// 所以可以放心查勤一点让补货更及时；只有「有缺口但找不到货」才走上面的长间隔退避
	private const int IdleCheckIntervalMin = 300;

	private const int IdleCheckIntervalMax = 600;

	protected override Job TryGiveJob(Pawn pawn)
	{
		if (!pawn.IsColonist || !pawn.RaceProps.Humanlike || pawn.Map == null || pawn.inventory == null || pawn.inventory.UnloadEverything)
		{
			return null;
		}
		CarryPolicyDatabase database = CarryPolicyDatabase.Instance;
		if (database == null || (database.nextCheckTick.TryGetValue(pawn, out int value) && Find.TickManager.TicksGame < value))
		{
			return null;
		}
		// 已超重的小人不再补货（与原版 JobGiver_PackFood 的门控一致；同时覆盖取膏路径无载重检查的问题）
		if (MassUtility.IsOverEncumbered(pawn))
		{
			ScheduleNextCheck(pawn, longCooldown: false);
			return null;
		}
		CarryPolicy carryPolicy = CarryPolicyUtility.CurrentPolicyFor(pawn);
		if (carryPolicy == null || carryPolicy.Count == 0)
		{
			ScheduleNextCheck(pawn, longCooldown: false);
			return null;
		}
		bool fullMapDeficiency = false;
		// 先满足明确指定的物品，再满足子类、父类，避免先拿到宽泛类别里的替代品。
		IEnumerable<CarryPolicyEntry> ordered = carryPolicy.entries;
		if (carryPolicy.Count > 1 && carryPolicy.entries.Any(e => e?.category != null))
		{
			ordered = carryPolicy.entries.OrderByDescending(e => e?.category?.treeNode?.nestDepth ?? int.MaxValue);
		}
		foreach (CarryPolicyEntry entry in ordered)
		{
			if (entry?.Target == null || entry.count <= 0f) continue;
			var quota = new CarryQuota(entry, pawn);
			if (!quota.NeedsRestock) continue;
			// 全部被排除或对应模组停用时，跳过寻路，避免让其他条目一起长时间退避。
			if (entry.category != null && !entry.category.DescendantThingDefs.Any(entry.Matches)) continue;
			bool needsFullMap = quota.NeedsFullMap(pawn);
			float maxDistance = needsFullMap
				? 9999f
				: Mathf.Max(0, CarryPolicyModHandle.Settings?.partialRestockDistance ?? CarryPolicySettings.DefaultPartialRestockDistance);
			if (!needsFullMap && maxDistance <= 0f)
			{
				continue;
			}
			// 优先拿地图上现成的（含库存里已储存的营养膏），找不到才去营养膏机现场取
			Job job = TryTakeInventoryJob(pawn, quota, maxDistance) ?? TryDispenserJob(pawn, entry, maxDistance);
			if (job != null)
			{
				return job;
			}
			// 只有全图搜索仍找不到货才触发长退避；仅有余量但当前距离仓库较远时走短间隔，回到附近能及时顺路补满
			if (needsFullMap)
			{
				fullMapDeficiency = true;
			}
		}
		ScheduleNextCheck(pawn, fullMapDeficiency);
		return null;
	}

	private Job TryDispenserJob(Pawn pawn, CarryPolicyEntry entry, float maxDistance)
	{
		float maxDistSq = maxDistance * maxDistance;
		Building_NutrientPasteDispenser bestDispenser = null;
		float bestDistSq = float.MaxValue;
		foreach (Building_NutrientPasteDispenser item in pawn.Map.listerBuildings.AllBuildingsColonistOfClass<Building_NutrientPasteDispenser>())
		{
			if (!entry.Matches(item.DispensableDef) || !item.CanDispenseNow || item.IsForbidden(pawn)
				|| item.DispensableDef.GetStatValueAbstract(StatDefOf.Mass) > MassUtility.FreeSpace(pawn))
			{
				continue;
			}
			float distSq = item.OccupiedRect().ClosestCellTo(pawn.Position).DistanceToSquared(pawn.Position);
			if (distSq > maxDistSq || distSq >= bestDistSq)
			{
				continue;
			}
			if (!pawn.CanReserve(item) || !pawn.CanReach(item, PathEndMode.Touch, Danger.Some))
			{
				continue;
			}
			bestDispenser = item;
			bestDistSq = distSq;
		}
		if (bestDispenser == null)
		{
			return null;
		}
		return JobMaker.MakeJob(CarryPolicyDefOf.CarryPolicyTakeFromDispenser, bestDispenser);
	}

	// 只做一次区域搜索。回退到全图时用游戏已有的按 def 索引，避免为每件
	// 不相干的物品做可达性检查，或为每个模组物品各跑一次寻路。
	private static IEnumerable<Thing> CategoryStock(Map map, CarryPolicyEntry entry)
	{
		foreach (ThingDef def in entry.category.DescendantThingDefs)
		{
			if (!entry.Matches(def)) continue;
			foreach (Thing stack in map.listerThings.ThingsMatching(ThingRequest.ForDef(def)))
			{
				yield return stack;
			}
		}
	}

	private static Job TryTakeInventoryJob(Pawn pawn, CarryQuota quota, float maxDistance)
	{
		CarryPolicyEntry entry = quota.Entry;
		float space = MassUtility.FreeSpace(pawn);
		int PickupCount(Thing t)
		{
			int wanted = Mathf.Min(t.stackCount, quota.Wanted(t.def));
			float mass = t.GetStatValue(StatDefOf.Mass);
			return mass > 0.0001f ? Mathf.Min(wanted, Mathf.FloorToInt(space / mass)) : wanted;
		}

		bool CanTake(Thing t)
		{
			if (!CarryQuota.Counts(entry, t) || t.IsForbidden(pawn)) return false;
			int count = PickupCount(t);
			return count > 0 && pawn.CanReserve(t, 10, count);
		}

		ThingRequest request = entry.thing != null ? ThingRequest.ForDef(entry.thing)
			: ThingRequest.ForGroup(ThingRequestGroup.HaulableEver);
		Thing thing = GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, request,
			PathEndMode.ClosestTouch, TraverseParms.For(pawn, Danger.Some), maxDistance, CanTake,
			entry.category == null ? null : CategoryStock(pawn.Map, entry));
		if (thing == null) return null;
		Job job = JobMaker.MakeJob(JobDefOf.TakeInventory, thing);
		job.count = PickupCount(thing);
		return job;
	}

	// longCooldown=true：有缺口但找不到货（刚跑过寻路且失败），长退避防反复寻路；
	// longCooldown=false：无缺口（只数了背包件数），短间隔轮询保证补货及时
	private void ScheduleNextCheck(Pawn pawn, bool longCooldown)
	{
		CarryPolicyDatabase instance = CarryPolicyDatabase.Instance;
		if (instance == null)
		{
			return;
		}
		Dictionary<Pawn, int> nextCheckTick = instance.nextCheckTick;
		nextCheckTick[pawn] = Find.TickManager.TicksGame + (longCooldown ? Rand.RangeInclusive(CheckIntervalMin, CheckIntervalMax) : Rand.RangeInclusive(IdleCheckIntervalMin, IdleCheckIntervalMax));
		if (nextCheckTick.Count > 128)
		{
			List<Pawn> list = new List<Pawn>();
			foreach (Pawn key in nextCheckTick.Keys)
			{
				if (key == null || key.Destroyed)
				{
					list.Add(key);
				}
			}
			foreach (Pawn item in list)
			{
				nextCheckTick.Remove(item);
			}
		}
	}
}
