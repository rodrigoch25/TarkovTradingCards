using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using EFT;
using EFT.Quests;
using HarmonyLib;
using SPT.Common.Http;

namespace TTC
{
    [BepInPlugin("com.ttc.client", "TTC", "3.1.0")]
    [BepInDependency("com.cshazey.questsextended", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        internal static MethodInfo CollectScavOrCultistMethod;
        internal static ManualLogSource Log;
        internal static HashSet<string> TransactionConditionIds;
        internal static Assembly QeAssembly;

        private static MethodInfo FindMethodByName(Assembly asm, string name)
        {
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            foreach (var t in types)
            {
                try
                {
                    var m = t.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    if (m != null) return m;
                }
                catch (AmbiguousMatchException) { }
            }
            return null;
        }

        private void Awake()
        {
            Log = Logger;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (asm.GetName().Name != "QuestsExtended") continue;
                    QeAssembly = asm;

                    var hideoutCtrlType = asm.GetType("QuestsExtended.Quests.HideoutQuestController");
                    CollectScavOrCultistMethod = hideoutCtrlType?.GetMethod(
                        "CollectScavOrCultist", BindingFlags.Public | BindingFlags.Static);
                    break;
                }

                var harmony = new Harmony("com.ttc.client");
                // Obfuscated class names (e.g. Class308) change between EFT builds, so locate
                // StartCultistsProduction by name instead of hard-referencing the class.
                var targetMethod = FindMethodByName(typeof(EAreaType).Assembly, "StartCultistsProduction");
                if (targetMethod != null)
                    harmony.Patch(targetMethod, postfix: new HarmonyMethod(typeof(CultistSacrificePatch), "Postfix"));
                else
                    Logger.LogWarning("[TTC] StartCultistsProduction not found; cultist circle quest tracking disabled");

                // Load transaction condition IDs
                TransactionConditionIds = LoadTransactionConditionIds();
                Logger.LogInfo($"[TTC] Loaded {TransactionConditionIds.Count} transaction condition IDs");

                if (TransactionConditionIds.Count > 0 && QeAssembly != null)
                {
                    var tradingCtrlType = QeAssembly.GetType("QuestsExtended.Quests.TradingQuestController");
                    if (tradingCtrlType != null)
                    {
                        // Patch SaleMade (synchronous — handles EarnMoneyOnTransaction)
                        var saleMade = tradingCtrlType.GetMethod("SaleMade", BindingFlags.Static | BindingFlags.Public);
                        if (saleMade != null)
                        {
                            harmony.Patch(saleMade, postfix: new HarmonyMethod(typeof(TransactionPersistPatch), "Postfix"));
                            Logger.LogInfo("[TTC] Patched SaleMade for transaction persistence");
                        }

                        // Patch PurchaseMade (launches coroutine — handles SpendMoneyOnTransaction)
                        var purchaseMade = tradingCtrlType.GetMethod("PurchaseMade", BindingFlags.Static | BindingFlags.Public);
                        if (purchaseMade != null)
                        {
                            harmony.Patch(purchaseMade, postfix: new HarmonyMethod(typeof(TransactionPersistPatch), "Postfix"));
                            Logger.LogInfo("[TTC] Patched PurchaseMade for transaction persistence");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"[TTC] Awake error: {ex.Message}");
            }
        }

        private static HashSet<string> LoadTransactionConditionIds()
        {
            var result = new HashSet<string>();
            try
            {
                var qeDir = Path.Combine(BepInEx.Paths.PluginPath, "QuestsExtended", "Quests");
                var file = Path.Combine(qeDir, "TTC_quests.json");
                if (!File.Exists(file)) return result;

                var lines = File.ReadAllLines(file);
                string lastCondId = null;
                foreach (var line in lines)
                {
                    var trimmed = line.Trim();
                    if (trimmed.Contains("\"ConditionId\""))
                    {
                        var start = trimmed.IndexOf(":") + 1;
                        lastCondId = trimmed.Substring(start).Trim().Trim(',').Trim('"');
                    }
                    else if (trimmed.Contains("\"ConditionType\"") && lastCondId != null)
                    {
                        var start = trimmed.IndexOf(":") + 1;
                        var condType = trimmed.Substring(start).Trim().Trim(',').Trim('"');
                        if (condType is "EarnMoneyOnTransaction" or "SpendMoneyOnTransaction" or "CompleteAnyTransaction")
                            result.Add(lastCondId);
                        lastCondId = null;
                    }
                }
            }
            catch (Exception ex)
            {
                Log?.LogWarning($"[TTC] Failed to load transaction conditions: {ex.Message}");
            }
            return result;
        }
    }

    /// <summary>
    /// After each trade, read QE's ProgressChecker values for transaction conditions
    /// and send them to the TTC server mod to update TaskConditionCounters in the profile.
    /// </summary>
    public static class TransactionPersistPatch
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Reads a field or property by name, walking up base classes.</summary>
        private static object GetMember(object obj, string name)
        {
            for (var t = obj.GetType(); t != null; t = t.BaseType)
            {
                var prop = t.GetProperty(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (prop != null && prop.GetIndexParameters().Length == 0) return prop.GetValue(obj, null);
                var field = t.GetField(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(obj);
            }
            return null;
        }

        public static void Postfix()
        {
            try
            {
                if (Plugin.TransactionConditionIds == null || Plugin.QeAssembly == null) return;

                var qecType = Plugin.QeAssembly.GetType("QuestsExtended.Quests.QuestExtendedController");
                if (qecType == null) return;

                var controller = UnityEngine.Object.FindObjectOfType(qecType);
                if (controller == null) return;

                var abstractCtrlField = qecType.GetField("_questAbstractController",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (abstractCtrlField == null) return;

                // The quest controller's class name is obfuscated and changes between EFT builds
                // (it was AbstractQuestControllerClass), so walk it by member names instead.
                var abstractCtrl = abstractCtrlField.GetValue(controller);
                if (abstractCtrl == null) return;

                var quests = GetMember(abstractCtrl, "Quests") as System.Collections.IEnumerable;
                if (quests == null) return;

                // Collect current values for transaction conditions
                var updates = new Dictionary<string, int>();
                foreach (var quest in quests)
                {
                    if (quest == null) continue;
                    var checkers = GetMember(quest, "ProgressCheckers") as System.Collections.IEnumerable;
                    if (checkers == null) continue;
                    foreach (var kvp in checkers)
                    {
                        if (kvp == null) continue;
                        var condition = GetMember(kvp, "Key");
                        var checker = GetMember(kvp, "Value");
                        var condId = condition == null ? null : GetMember(condition, "id")?.ToString();
                        if (condId == null || !Plugin.TransactionConditionIds.Contains(condId)) continue;

                        var raw = checker == null ? null : GetMember(checker, "CurrentValue");
                        if (raw == null) continue;
                        var currentValue = (int)Convert.ToDouble(raw);
                        if (currentValue > 0)
                            updates[condId] = currentValue;
                    }
                }

                if (updates.Count == 0) return;

                // Send to server — format: {"counters": {"condId": value, ...}}
                var inner = string.Join(",", updates.Select(u => $"\"{u.Key}\":{u.Value}"));
                var json = "{\"counters\":{" + inner + "}}";
                RequestHandler.PostJson("/ttc/syncCounters", json);
                Plugin.Log?.LogDebug($"[TTC] Sent {updates.Count} transaction counters to server");
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[TTC] TransactionPersist error: {ex.Message}");
            }
        }
    }

    public static class CultistSacrificePatch
    {
        public static void Postfix()
        {
            try
            {
                Plugin.CollectScavOrCultistMethod?.Invoke(null, new object[] { (EAreaType)27 });
            }
            catch (Exception) { }
        }
    }
}
