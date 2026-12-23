using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace _CarryPolicy;

public class CarryPolicyEntry : IExposable
{
	public ThingDef thing;

	// 单品和整类二选一。类别只记录例外，新装模组的同类物品会自动参与。
	public ThingCategoryDef category;

	public HashSet<string> excluded;

	// 食物：份数（1 份 = 普通成人一顿的量）；其他物品：件数。
	public float count;

	// UI 编辑缓冲（不存档）
	public string countBuffer;

	// 跨存档配置中当前未加载 Mod 的物品 defName（仅跨存档 ModSettings 使用）
	public string unloadedDefName;

	public string unloadedCategoryName;

	public Def Target => (Def)thing ?? category;

	public bool IsFood => thing != null ? thing.IsNutritionGivingIngestible : IsFoodCategory(category);

	public static bool IsFoodCategory(ThingCategoryDef category)
	{
		for (var c = category; c != null; c = c.parent)
		{
			if (c == ThingCategoryDefOf.Foods) return true;
		}
		return false;
	}

	public bool Matches(ThingDef def)
	{
		if (thing != null) return def == thing;
		return category != null && CarryPolicyUtility.Selectable(def) && def.IsWithinCategory(category)
			&& (!IsFood || def.IsNutritionGivingIngestible) && excluded?.Contains(def.defName) != true;
	}

	public CarryPolicyEntry Copy()
	{
		return new CarryPolicyEntry
		{
			thing = thing,
			category = category,
			unloadedDefName = unloadedDefName,
			unloadedCategoryName = unloadedCategoryName,
			excluded = excluded == null ? null : new HashSet<string>(excluded),
			count = count
		};
	}

	public void ExposeData()
	{
		Scribe_Defs.Look(ref thing, "thing");
		Scribe_Defs.Look(ref category, "category");
		if (category != null)
		{
			Scribe_Collections.Look(ref excluded, "excluded", LookMode.Value);
		}
		Scribe_Values.Look(ref count, "count", 1f);
	}
}

public class CarryPolicy : Policy
{
	public List<CarryPolicyEntry> entries = new List<CarryPolicyEntry>();

	public int Count => entries.Count;

	public CarryPolicyEntry this[int index] => entries[index];

	public CarryPolicyEntry EntryFor(ThingDef def)
	{
		if (def == null)
		{
			return null;
		}
		return entries.FirstOrDefault(e => e.thing == def);
	}

	protected override string LoadKey => "CarryPolicy";

	public override void ExposeData()
	{
		base.ExposeData();
		Scribe_Collections.Look(ref entries, "entries", LookMode.Deep);
		// 旧存档只有 thing。整类条目的 thing 为空，不能当作缺失物品清掉。
		if (Scribe.mode == LoadSaveMode.PostLoadInit)
		{
			entries ??= new List<CarryPolicyEntry>();
			entries.RemoveAll(e => e?.Target == null);
		}
	}

	public override void CopyFrom(Policy other)
	{
		if (!(other is CarryPolicy carryPolicy))
		{
			return;
		}
		entries = carryPolicy.entries.Select(e => e.Copy()).ToList();
	}
}

public class CarryPolicyDatabase : GameComponent
{
	public static Func<IEnumerable<CarryPolicy>> CrossSavePoliciesProvider;

	public List<CarryPolicy> policies = new List<CarryPolicy>();

	public Dictionary<Pawn, CarryPolicy> assignments = new Dictionary<Pawn, CarryPolicy>();

	// JobGiver_CarryPolicy 的节流表（不存档）。必须随 GameComponent 每局新建，
	// 不能 static——绝对 tick 跨存档存活会让老档的大 tick 值使新档长期不补货
	public readonly Dictionary<Pawn, int> nextCheckTick = new Dictionary<Pawn, int>();

	private bool initializedFromCrossSave;

	public List<CarryPolicy> AllPolicies => policies;

	public CarryPolicyDatabase()
	{
	}

	public CarryPolicyDatabase(Game game)
	{
	}

	public static CarryPolicyDatabase Instance => Current.Game?.GetComponent<CarryPolicyDatabase>();

	public override void StartedNewGame()
	{
		base.StartedNewGame();
		InitializeNewGamePoliciesIfNeeded();
	}

	public override void ExposeData()
	{
		if (Scribe.mode == LoadSaveMode.Saving && assignments != null)
		{
			foreach (Pawn key in assignments.Keys.ToList())
			{
				if (key == null || key.Destroyed || assignments[key] == null)
				{
					assignments.Remove(key);
				}
			}
		}
		Scribe_Collections.Look(ref policies, "carryPolicies", LookMode.Deep);
		Scribe_Collections.Look(ref assignments, "carryAssignments", LookMode.Reference, LookMode.Reference);
		if (Scribe.mode == LoadSaveMode.PostLoadInit)
		{
			policies ??= new List<CarryPolicy>();
			policies.RemoveAll((CarryPolicy p) => p == null);
			assignments ??= new Dictionary<Pawn, CarryPolicy>();
			foreach (Pawn key in assignments.Keys.ToList())
			{
				if (key == null || key.Destroyed || assignments[key] == null || !policies.Contains(assignments[key]))
				{
					assignments.Remove(key);
				}
			}
		}
	}

	private void InitializeNewGamePoliciesIfNeeded()
	{
		if (initializedFromCrossSave || policies.Count > 0)
		{
			return;
		}
		initializedFromCrossSave = true;
		IEnumerable<CarryPolicy> templates = CrossSavePoliciesProvider?.Invoke();
		if (templates == null)
		{
			return;
		}
		foreach (CarryPolicy template in templates)
		{
			if (template == null)
			{
				continue;
			}
			CarryPolicy copy = MakeNewPolicy();
			copy.label = template.label.NullOrEmpty() ? "UnnamedPolicy".Translate().ToString() : template.label;
			if (template.entries == null)
			{
				continue;
			}
			foreach (CarryPolicyEntry entry in template.entries)
			{
				if (entry?.Target != null)
				{
					copy.entries.Add(entry.Copy());
				}
			}
		}
	}

	public CarryPolicy MakeNewPolicy()
	{
		int num = 0;
		foreach (CarryPolicy policy in policies)
		{
			if (policy.id > num)
			{
				num = policy.id;
			}
		}
		CarryPolicy carryPolicy = new CarryPolicy
		{
			id = num + 1,
			label = "CarryPolicy".Translate() + " " + (num + 1)
		};
		policies.Add(carryPolicy);
		return carryPolicy;
	}

	public CarryPolicy DefaultCarryPolicy()
	{
		if (policies.Count == 0 && Current.Game?.InitData != null)
		{
			InitializeNewGamePoliciesIfNeeded();
		}
		if (policies.Count == 0)
		{
			MakeNewPolicy().label = "DefaultCarryPolicy".Translate();
		}
		return policies[0];
	}

	public void SetDefault(CarryPolicy policy)
	{
		if (policies.Remove(policy))
		{
			policies.Insert(0, policy);
		}
	}

	public AcceptanceReport TryDelete(CarryPolicy policy)
	{
		if (assignments.Count > 0)
		{
			HashSet<Pawn> aliveColonyPawns = new HashSet<Pawn>(PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive);
			foreach (Pawn item in assignments.Keys.ToList())
			{
				if (assignments[item] != policy)
				{
					continue;
				}
				if (item == null || item.Destroyed || item.Dead || !aliveColonyPawns.Contains(item))
				{
					assignments.Remove(item);
				}
				else
				{
					return "CarryPolicyInUse".Translate(item.LabelShortCap);
				}
			}
		}
		if (!policies.Remove(policy))
		{
			return false;
		}
		if (policies.Count == 0)
		{
			DefaultCarryPolicy();
		}
		return true;
	}
}

public static class CarryPolicyUtility
{
	// Need_Food.BaseHungerRate：普通成人 = 1.0 * 1.0 * 2.6666667e-5/刻
	public const float BaselineHungerFallPerHour = 2.6666667e-5f * 2500f;

	public const float MealNutritionBaseline = 0.9f;

	// 1 份 = 普通成人一顿正餐维持的时间（≈13.5 小时）
	public static readonly float HoursPerPortion = MealNutritionBaseline / BaselineHungerFallPerHour;

	public static CarryPolicy CurrentPolicyFor(Pawn pawn)
	{
		CarryPolicyDatabase instance = CarryPolicyDatabase.Instance;
		if (instance == null || pawn == null)
		{
			return null;
		}
		if (!instance.assignments.TryGetValue(pawn, out var value))
		{
			return instance.DefaultCarryPolicy();
		}
		return value ?? instance.DefaultCarryPolicy();
	}

	public static void SetPolicyFor(Pawn pawn, CarryPolicy policy)
	{
		CarryPolicyDatabase.Instance.assignments[pawn] = policy;
	}

	// 该小人 1 份对应的营养量（基准成人恰为 0.9；随基因/体型/疾病等浮动）
	public static float NutritionPerPortion(Pawn pawn)
	{
		if (pawn?.needs?.food == null)
		{
			return MealNutritionBaseline;
		}
		float num = pawn.needs.food.FoodFallPerTickAssumingCategory(HungerCategory.Fed) * 2500f * HoursPerPortion;
		if (num < 0.05f)
		{
			return MealNutritionBaseline;
		}
		return num;
	}

	// 该小人应持有的目标件数
	public static int TargetCount(CarryPolicyEntry entry, Pawn pawn)
	{
		if (entry?.thing == null || entry.count <= 0f)
		{
			return 0;
		}
		if (!entry.IsFood)
		{
			return Mathf.Max(0, Mathf.RoundToInt(entry.count));
		}
		return Mathf.CeilToInt(entry.count * NutritionPerPortion(pawn) / ItemNutrition(entry.thing));
	}

	// UI 用：按普通成人估算的目标件数
	public static int BaselineTargetCount(CarryPolicyEntry entry)
	{
		if (entry?.thing == null || entry.count <= 0f)
		{
			return 0;
		}
		if (!entry.IsFood)
		{
			return Mathf.Max(0, Mathf.RoundToInt(entry.count));
		}
		return Mathf.CeilToInt(entry.count * MealNutritionBaseline / ItemNutrition(entry.thing));
	}

	public static float ItemNutrition(ThingDef def)
	{
		float num = def.GetStatValueAbstract(StatDefOf.Nutrition);
		if (num <= 0f)
		{
			num = 0.05f;
		}
		return num;
	}

	// 食物：低于半份（或配置不足 1 份时低于一半配置量）视为近乎耗尽，允许全图补货；
	// 非食物：数量归零时允许全图补货。仍有余量时只在顺路半径内补满。
	public static bool NeedsFullMapRestock(CarryPolicyEntry entry, Pawn pawn, int currentCount)
	{
		if (currentCount <= 0)
		{
			return true;
		}
		if (entry?.thing == null || !entry.IsFood)
		{
			return false;
		}
		float fullMapPortions = Mathf.Min(0.5f, Mathf.Max(0f, entry.count) * 0.5f);
		float thresholdNutrition = NutritionPerPortion(pawn) * fullMapPortions;
		float currentNutrition = currentCount * ItemNutrition(entry.thing);
		return currentNutrition + 0.0001f < thresholdNutrition;
	}

	// 可选范围：能进背包的物品（Item 类别 + 可搬运；排除尸体）
	public static bool Selectable(ThingDef def)
	{
		if (def == null || def.thingClass == null || def.category != ThingCategory.Item || !def.EverHaulable)
		{
			return false;
		}
		return !typeof(Corpse).IsAssignableFrom(def.thingClass);
	}
}
