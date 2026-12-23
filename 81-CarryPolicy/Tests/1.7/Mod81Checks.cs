using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RW17.Validation;
public static class Mod81Checks
{
    public const string PackageId = "RunningBugs.CarryPolicy";
    public static void Run(Map map)
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "CarryPolicy");
        const string owner = "com.RunningBugs.CarryPolicy";
        MethodInfo unload = AccessTools.PropertyGetter(typeof(Pawn_InventoryTracker), "FirstUnloadableThing");
        MethodInfo drop = AccessTools.Method(typeof(JobGiver_DropUnusedInventory), "Drop");
        foreach (var target in new[] { unload, drop })
            Require(Harmony.GetPatchInfo(target)?.Prefixes.Any(p => p.owner == owner && p.PatchMethod.DeclaringType.Assembly == assembly) == true,
                "Actual inventory prefix registered on " + target.Name);
        var jobGiver = DefDatabase<ThinkTreeDef>.GetNamed("Humanlike").thinkRoot.ThisAndChildrenRecursive.OfType<ThinkNode_JobGiver>()
            .Single(n => n.GetType().FullName == "_CarryPolicy.JobGiver_CarryPolicy");
        Require(DefDatabase<PawnTableDef>.GetNamed("Assign").columns.Any(c => c.workerClass.FullName == "_CarryPolicy.PawnColumnWorker_CarryPolicy"),
            "Actual Assign table XML contains the carry policy column.");
        Type utility = assembly.GetType("_CarryPolicy.CarryPolicyUtility", true), dbType = assembly.GetType("_CarryPolicy.CarryPolicyDatabase", true);
        Type modHandleType = assembly.GetType("_CarryPolicy.CarryPolicyModHandle", true);
        Mod modHandle = LoadedModManager.GetMod(modHandleType);
        Require(modHandle != null && !modHandle.SettingsCategory().NullOrEmpty(), "Mod handle and Mod Settings category are registered.");
        Require(dbType.GetField("CrossSavePoliciesProvider").GetValue(null) != null, "CrossSavePoliciesProvider is wired at startup.");
        object db = Current.Game.GetComponent(dbType); Require(db != null, "Actual per-Game policy database is registered.");
        var policies = (IList)dbType.GetField("policies").GetValue(db); var originals = policies.Cast<object>().ToList();
        IDictionary assignments = (IDictionary)dbType.GetField("assignments").GetValue(db);
        IDictionary next = (IDictionary)dbType.GetField("nextCheckTick").GetValue(db);
        Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
            forceGenerateNewPawn: true, forceNoBackstory: true, forceNoGear: true, canGeneratePawnRelations: false));
        var owned = new List<Thing> { pawn }; var originalThings = map.listerThings.AllThings.ToHashSet();
        object policy = null;
        IntVec3 cell = CellRect.CenteredOn(map.Center, 25).First(c => c.InBounds(map) && !c.Fogged(map) && c.Standable(map) && c.GetThingList(map).Count == 0 &&
            (c + IntVec3.East).InBounds(map) && (c + IntVec3.East).Standable(map) && (c + IntVec3.East).GetThingList(map).Count == 0);
        Type entryType = assembly.GetType("_CarryPolicy.CarryPolicyEntry", true);
        object Entry(ThingDef def, float count) { object e = Activator.CreateInstance(entryType); entryType.GetField("thing").SetValue(e, def); entryType.GetField("count").SetValue(e, count); return e; }
        object Group(ThingCategoryDef category, float count, params ThingDef[] excluded)
        {
            object e = Entry(null, count);
            entryType.GetField("category").SetValue(e, category);
            entryType.GetField("excluded").SetValue(e, excluded.Select(def => def.defName).ToHashSet());
            return e;
        }
        int Target(object entry) => (int)utility.GetMethod("TargetCount").Invoke(null, new object[] { entry, pawn });
        int Baseline(object entry) => (int)utility.GetMethod("BaselineTargetCount").Invoke(null, new object[] { entry });
        void Fresh() { next.Remove(pawn); pawn.inventory.UnloadEverything = false; }
        Job Give() => jobGiver.TryIssueJobPackage(pawn, default).Job;
        Thing Inventory(ThingDef def, int count)
        { Thing thing = ThingMaker.MakeThing(def); thing.stackCount = count; owned.Add(thing); Require(pawn.inventory.innerContainer.TryAdd(thing), "Real native inventory accepts fixture stack."); return thing; }
        try
        {
            GenSpawn.Spawn(pawn, cell, map); pawn.inventory.innerContainer.ClearAndDestroyContents(); pawn.inventoryStock.stockEntries.Clear();
            policy = dbType.GetMethod("MakeNewPolicy").Invoke(db, null); utility.GetMethod("SetPolicyFor").Invoke(null, new[] { pawn, policy });
            Require(ReferenceEquals(utility.GetMethod("CurrentPolicyFor").Invoke(null, new object[] { pawn }), policy), "Actual Pawn reference assignment resolves the selected policy.");
            Require(!((AcceptanceReport)dbType.GetMethod("TryDelete").Invoke(db, new[] { policy })).Accepted, "An actually assigned live Pawn prevents policy deletion.");
            IList entries = (IList)policy.GetType().GetField("entries").GetValue(policy);
            InventoryStockGroupDef medicineGroup = DefDatabase<InventoryStockGroupDef>.AllDefs.First(g => g.thingDefs.Contains(ThingDefOf.MedicineIndustrial));
            ThingDef medicine = medicineGroup.thingDefs.First(d => d.stackLimit >= 10 && map.listerThings.ThingsOfDef(d).Count == 0);
            int nativeQuota = Math.Min(3, medicineGroup.max);
            Require(nativeQuota > 1, $"Native medicine stock supplies two distinct valid quotas (min={medicineGroup.min}, max={medicineGroup.max}).");
            object medEntry = Entry(medicine, 1), steelEntry = Entry(ThingDefOf.Steel, 5); entries.Add(medEntry); entries.Add(steelEntry);
            pawn.inventoryStock.SetThingForGroup(medicineGroup, medicine); pawn.inventoryStock.SetCountForGroup(medicineGroup, nativeQuota);
            Thing med = Inventory(medicine, nativeQuota), steel = Inventory(ThingDefOf.Steel, 9);
            var actual = pawn.inventory.FirstUnloadableThing;
            Require(actual.Thing == steel && actual.Count == 4, "Actual getter scans past native-stock-protected medicine and keeps five policy steel.");
            var patch = Harmony.GetPatchInfo(unload).Prefixes.Single(p => p.owner == owner); var control = new Harmony(owner);
            ThingCount native;
            control.Unpatch(unload, patch.PatchMethod);
            try { native = pawn.inventory.FirstUnloadableThing; }
            finally { control.Patch(unload, prefix: new HarmonyMethod(patch.PatchMethod) { priority = patch.priority, before = patch.before, after = patch.after }); }
            Require(native.Thing == steel && native.Count == 9, "Same actual native inventory without this exact prefix unloads all steel.");
            pawn.inventory.UnloadEverything = true; Require(pawn.inventory.UnloadEverything, "Real unload setter remains active when later non-kept cargo exists."); pawn.inventory.UnloadEverything = false;
            object milkEntry = Entry(DefDatabase<ThingDef>.GetNamed("Milk"), 1); entries.Clear(); entries.Add(milkEntry);
            int milkTarget = Target(milkEntry);
            Require(Baseline(milkEntry) == 18 && Baseline(Entry(ThingDefOf.MealSimple, 1)) == 1 && milkTarget > 0 && milkTarget < 40,
                "Actual meal/milk nutrition conversion and Pawn-specific target have valid physical quantities.");
            pawn.inventory.innerContainer.ClearAndDestroyContents(); Thing milk = Inventory(DefDatabase<ThingDef>.GetNamed("Milk"), 40);
            object dropper = new JobGiver_DropUnusedInventory(); drop.Invoke(dropper, new object[] { pawn, milk });
            Require(pawn.inventory.Count(DefDatabase<ThingDef>.GetNamed("Milk")) == milkTarget && map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed("Milk")).Where(t => !originalThings.Contains(t)).Sum(t => t.stackCount) == 40 - milkTarget,
                "Actual private Drop path puts only excess milk on the real map and keeps the exact policy quota.");
            drop.Invoke(dropper, new object[] { pawn, pawn.inventory.innerContainer.First(t => t.def == DefDatabase<ThingDef>.GetNamed("Milk")) });
            Require(pawn.inventory.Count(DefDatabase<ThingDef>.GetNamed("Milk")) == milkTarget, "Actual repeat Drop protects milk at quota.");
            entries.Clear(); pawn.inventory.innerContainer.ClearAndDestroyContents(); pawn.inventoryStock.stockEntries.Clear(); Fresh(); Require(Give() == null, "Actual injected job giver has no work for an empty policy.");
            int delay = (int)next[pawn] - Find.TickManager.TicksGame; Require(delay >= 300 && delay <= 600, "No-deficit actual scheduling uses the short cooldown.");
            entryType.GetField("count").SetValue(medEntry, 3f);
            entries.Add(medEntry); Fresh(); Require(Give() == null, "A real missing stock creates no pickup job.");
            delay = (int)next[pawn] - Find.TickManager.TicksGame; Require(delay >= 2500 && delay <= 5000, "Missing reachable stock schedules long backoff.");
            Thing supply = ThingMaker.MakeThing(medicine); supply.stackCount = 10; owned.Add(supply); GenSpawn.Spawn(supply, cell + IntVec3.East, map);
            Require(Give() == null, "Actual per-Pawn throttle prevents immediate rescan."); Fresh(); Job job = Give();
            Require(job?.def == JobDefOf.TakeInventory && job.targetA.Thing == supply && job.count == 3, "Actual injected giver selects real reachable stock and only the deficit count.");
            pawn.jobs.StartJob(job, JobCondition.InterruptForced);
            if (pawn.inventory.Count(medicine) != 3)
            {
                Require(pawn.jobs.curDriver is JobDriver_TakeInventory, "Native inventory JobDriver was initialized.");
                var toils = (List<Toil>)AccessTools.Field(typeof(JobDriver), "toils").GetValue(pawn.jobs.curDriver); toils.Last().initAction();
            }
            Require(pawn.inventory.Count(medicine) == 3 && supply.stackCount == 7, "Real native TakeToInventory moves only the three requested items.");
            if (pawn.jobs.curJob != null) pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            // Distance-gated partial restock: non-empty item skips distant stock, takes nearby stock, and depleted item takes distant stock
            MethodInfo needsFullMapMethod = utility.GetMethod("NeedsFullMapRestock");
            Require((bool)needsFullMapMethod.Invoke(null, new object[] { Entry(ThingDefOf.MealSimple, 5f), pawn, 0 }), "Depleted meal requires full-map restock.");
            Require(!(bool)needsFullMapMethod.Invoke(null, new object[] { Entry(ThingDefOf.MealSimple, 5f), pawn, 1 }), "One remaining meal uses nearby partial restock.");
            object fiveMilk = Entry(DefDatabase<ThingDef>.GetNamed("Milk"), 5f);
            Require((bool)needsFullMapMethod.Invoke(null, new object[] { fiveMilk, pawn, 2 }), "Tiny leftover milk fragments (<0.5 portion) still require full-map restock.");
            Require(!(bool)needsFullMapMethod.Invoke(null, new object[] { fiveMilk, pawn, milkTarget }), "At least one portion of milk uses nearby partial restock.");
            IntVec3 farCell = map.AllCells.First(c => c.InBounds(map) && !c.Fogged(map) && c.Standable(map) && c.GetThingList(map).Count == 0 &&
                c.DistanceTo(cell) > 30f && pawn.CanReach(c, PathEndMode.ClosestTouch, Danger.Some));
            supply.Destroy(DestroyMode.Vanish);
            Thing farSupply = ThingMaker.MakeThing(medicine); farSupply.stackCount = 10; owned.Add(farSupply); GenSpawn.Spawn(farSupply, farCell, map);
            pawn.inventory.innerContainer.ClearAndDestroyContents(); Inventory(medicine, 1);
            entryType.GetField("count").SetValue(medEntry, 5f); entries.Clear(); entries.Add(medEntry);
            Fresh(); Require(Give() == null, "Non-empty stock skips distant supply beyond partial restock distance.");
            delay = (int)next[pawn] - Find.TickManager.TicksGame; Require(delay >= 300 && delay <= 600, "Distance-skipped partial restock schedules short cooldown so returning near storage tops up promptly.");
            pawn.inventory.innerContainer.ClearAndDestroyContents(); Fresh();
            Job farJob = Give();
            Require(farJob?.def == JobDefOf.TakeInventory && farJob.targetA.Thing == farSupply && farJob.count == 5, "Depleted stock fetches full deficit from distant supply.");
            farSupply.Destroy(DestroyMode.Vanish);

            // A category is one shared minimum. Existing stock, exceptions and specific requests
            // must all agree with the actual inventory getter and the native Drop job.
            Thing Supply(ThingDef def, int count, IntVec3 pos)
            {
                Thing t = ThingMaker.MakeThing(def); t.stackCount = count; owned.Add(t);
                GenSpawn.Spawn(t, pos, map); return t;
            }
            var herbal = ThingDefOf.MedicineHerbal;
            var industrial = ThingDefOf.MedicineIndustrial;
            var ultra = ThingDefOf.MedicineUltratech;
            var east = cell + IntVec3.East;
            var meds = Group(ThingCategoryDefOf.Medicine, 3f, ultra);
            entries.Clear(); entries.Add(meds);
            pawn.inventory.innerContainer.ClearAndDestroyContents();
            Inventory(herbal, 1);
            var excludedSupply = Supply(ultra, 7, cell);
            var usableSupply = Supply(industrial, 7, east);
            Fresh(); job = Give();
            Require(job?.targetA.Thing == usableSupply && job.count == 2,
                "One herbal + two industrial completes three medicines, ignoring closer excluded glitterworld medicine.");
            usableSupply.SetForbidden(true, false); Fresh();
            Require(Give()?.targetA.Thing != usableSupply, "A forbidden category member cannot be picked up.");
            usableSupply.Destroy(); excludedSupply.Destroy();
            var existingIndustrial = Inventory(industrial, 2);
            Fresh(); Require(Give() == null && pawn.inventory.FirstUnloadableThing.Thing == null,
                "Mixed stacks at a shared quota are protected and no extra medicine is requested.");
            var ignored = Inventory(ultra, 3);
            Require(pawn.inventory.FirstUnloadableThing.Thing == ignored && pawn.inventory.FirstUnloadableThing.Count == 3,
                "An excluded member is still unloadable, past protected stacks.");
            ignored.Destroy();
            entries.Add(Entry(herbal, 2));
            var herbs = Supply(herbal, 7, east);
            Fresh(); job = Give();
            Require(job?.targetA.Thing == herbs && job.count == 1, "Specific top-up still runs when the category is full.");
            Inventory(herbal, 1); herbs.Destroy();
            actual = pawn.inventory.FirstUnloadableThing;
            Require(actual.Thing == existingIndustrial && actual.Count == 1,
                "Specific herbal stock counts toward the category and only one excess industrial medicine is released.");
            pawn.inventory.innerContainer.ClearAndDestroyContents();
            var anyGoods = Group(ThingCategoryDefOf.Manufactured, 3);
            entries.Clear(); entries.Add(anyGoods); entries.Add(meds);
            var nested = Supply(industrial, 7, east);
            var textile = Supply(DefDatabase<ThingDef>.GetNamed("Cloth"), 7, cell);
            Fresh(); job = Give();
            Require(job?.targetA.Thing == nested && job.count == 3, "A more specific subcategory precedes the broad parent even if the parent was added first.");
            nested.Destroy(); textile.Destroy(); Inventory(industrial, 3);
            Fresh(); Require(Give() == null, "Three medicines also satisfy the parent manufactured quota.");
            pawn.inventory.innerContainer.ClearAndDestroyContents(); Inventory(herbal, 1);
            var farMed = Supply(industrial, 5, farCell);
            entries.Clear(); entries.Add(meds); Fresh();
            Require(Give()?.targetA.Thing != farMed, "Category remainders respect the configured nearby top-up distance.");
            pawn.inventory.innerContainer.ClearAndDestroyContents(); Fresh();
            // Exclude other medicine defs so naturally generated stock cannot affect this distance check.
            entries.Clear(); entries.Add(Group(ThingCategoryDefOf.Medicine, 3, ultra, herbal));
            Require(Give()?.targetA.Thing == farMed, "Depleted category can restock beyond the nearby radius.");
            farMed.Destroy();

            var milkDef = DefDatabase<ThingDef>.GetNamed("Milk");
            float portion = (float)utility.GetMethod("NutritionPerPortion").Invoke(null, new object[] { pawn });
            ThingDef[] nonMilkOrMeal = ThingCategoryDefOf.Foods.DescendantThingDefs.Where(d => d != milkDef && d != ThingDefOf.MealSimple).ToArray();
            entries.Clear(); entries.Add(Group(ThingCategoryDefOf.Foods, 1.35f / portion, nonMilkOrMeal));
            Inventory(ThingDefOf.MealSimple, 1);
            var nearbyMilk = Supply(milkDef, 30, cell);
            Fresh(); job = Give();
            Require(job?.targetA.Thing == nearbyMilk && job.count == 9, "Mixed food uses nutrition of the selected candidate to fill only the remaining 0.45.");
            var milkForGroup = Inventory(milkDef, 13);
            actual = pawn.inventory.FirstUnloadableThing;
            Require(actual.Thing == milkForGroup && actual.Count == 4, "A shared food allowance keeps one meal and nine milk.");
            drop.Invoke(dropper, new object[] { pawn, milkForGroup });
            Require(pawn.inventory.Count(milkDef) == 9, "Drop releases four excess milk and protects the shared food amount.");
            Fresh(); Require(Give() == null, "Rounding does not trigger another milk job after an exact nutrition match.");
            var keptMilk = pawn.inventory.innerContainer.Single(t => t.def == milkDef);
            keptMilk.TryGetComp<CompRottable>().RotImmediately();
            actual = pawn.inventory.FirstUnloadableThing;
            Require(actual.Thing == keptMilk && actual.Count == 9, "Spoiled milk no longer counts toward the food allowance.");
            Fresh(); job = Give();
            Require(job?.targetA.Thing?.def == milkDef && job.count == 9 && !job.targetA.Thing.IsNotFresh(),
                "Spoiled food creates a deficit that only fresh items fill.");
            if (!nearbyMilk.Destroyed) nearbyMilk.Destroy();
            pawn.inventory.innerContainer.ClearAndDestroyContents(); entries.Clear(); entries.Add(Entry(ThingDefOf.MealNutrientPaste, 1)); Fresh();
            ThingDef dispenserDef = ThingDefOf.NutrientPasteDispenser;
            IntVec3 center = CellRect.CenteredOn(map.Center, 60).First(c => GenAdj.OccupiedRect(c, Rot4.North, dispenserDef.size).Cells.All(n =>
                n.InBounds(map) && !n.Fogged(map) && n.Standable(map) && n.GetThingList(map).Count == 0));
            var dispenser = (Building_NutrientPasteDispenser)ThingMaker.MakeThing(dispenserDef); owned.Add(dispenser); dispenser.SetFaction(Faction.OfPlayer); GenSpawn.Spawn(dispenser, center, map);
            IntVec3 hopperCell = dispenser.AdjCellsCardinalInBounds.First(c => c.Standable(map) && c.GetThingList(map).Count == 0);
            Thing hopper = ThingMaker.MakeThing(ThingDefOf.Hopper); owned.Add(hopper); hopper.SetFaction(Faction.OfPlayer); GenSpawn.Spawn(hopper, hopperCell, map);
            Thing corn = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RawCorn")); corn.stackCount = 30; owned.Add(corn); GenSpawn.Spawn(corn, hopperCell, map);
            dispenser.powerComp.PowerOn = true;
            Require(dispenser.CanDispenseNow && pawn.CanReach(dispenser, PathEndMode.Touch, Danger.Some) && map.listerThings.ThingsOfDef(ThingDefOf.MealNutrientPaste).Count == 0,
                "A genuine powered dispenser/hopper/feedstock is reachable with no existing floor paste.");
            Job pasteJob = Give(); Require(pasteJob?.def == DefDatabase<JobDef>.GetNamed("CarryPolicyTakeFromDispenser") && pasteJob.targetA.Thing == dispenser,
                "Actual injected job giver selects the real working paste dispenser.");
            var meals = DefDatabase<ThingCategoryDef>.GetNamed("FoodMeals");
            entries.Clear(); entries.Add(Group(meals, 1, meals.DescendantThingDefs.ToArray())); Fresh();
            Require(Give() == null, "A fully excluded category cannot fall back to a paste dispenser.");
            delay = (int)next[pawn] - Find.TickManager.TicksGame;
            Require(delay >= 300 && delay <= 600, "An empty category does not impose missing-stock backoff on other entries.");
            entries.Clear(); entries.Add(Group(meals, 1, meals.DescendantThingDefs.Where(d => d != ThingDefOf.MealNutrientPaste).ToArray())); Fresh();
            pasteJob = Give();
            Require(pasteJob?.targetA.Thing == dispenser, "A meal category can fall back to its allowed dispenser output.");
            pawn.jobs.StartJob(pasteJob, JobCondition.InterruptForced);
            Require(pawn.jobs.curDriver?.GetType().Assembly == assembly, "Actual paste Job resolves to this MOD's driver.");
            int feedBefore = corn.stackCount;
            var pasteToils = (List<Toil>)AccessTools.Field(typeof(JobDriver), "toils").GetValue(pawn.jobs.curDriver); pasteToils.Last().initAction();
            Require(pawn.inventory.Count(ThingDefOf.MealNutrientPaste) == 1 && corn.stackCount < feedBefore,
                "The actual driver's native TryDispenseFood produces one inventory meal and consumes real hopper feedstock.");
            dispenser.powerComp.PowerOn = false;
            if (pawn.jobs.curJob != null) pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            pawn.inventory.innerContainer.ClearAndDestroyContents(); Fresh(); Require(Give() == null, "Actual powered-off dispenser is not selected.");
            Log.Message("[RW17.Validation] Mod81 checks passed: actual_xml_node_column, per_game_database_assignment_delete_guard, native_vs_mod_unload_scan, " +
                "unload_setter, physical_nutrition, actual_drop_excess_quota, short_long_throttle, real_pickup_deficit_and_transfer, powered_dispenser_hopper_feed, actual_driver_one_meal, no_power_guard, " +
                "shared_medicine_quota, excluded_members, nested_categories, specific_minimum, category_distance, mixed_food_nutrition, group_drop_and_unload, dispenser_filter");
        }
        finally
        {
            if (pawn.Spawned && pawn.jobs.curJob != null) pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            foreach (Thing thing in map.listerThings.AllThings.Where(t => !originalThings.Contains(t)).ToList()) if (!thing.Destroyed) thing.Destroy(DestroyMode.Vanish);
            foreach (Thing thing in owned) if (!thing.Destroyed) thing.Destroy(DestroyMode.Vanish);
            assignments.Remove(pawn); next.Remove(pawn);
            foreach (object value in policies.Cast<object>().Where(p => !originals.Contains(p)).ToList()) policies.Remove(value);
        }
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
