using System.Text.Json.Nodes;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Utils;
using TTC.Mod.Models;
using TTC.Mod.Services.Common;

namespace TTC.Mod.Services.Quests;

[Injectable]
/// <summary>
/// Trims Kolya's quest list to reduce lag on the trader Tasks screen.
/// TTC registers ~340 quests; locked ones are already hidden by their per-theme chains, but every
/// completed quest stays in the list the client builds on open. When hide_completed_quests is on,
/// completed Kolya quests are dropped from /client/quest/list (profile progress is untouched).
/// </summary>
public sealed class QuestListTrimRouter(
    JsonUtil jsonUtil,
    ProfileHelper profileHelper,
    State state,
    ISptLogger<QuestListTrimRouter> logger
) : StaticRouter(jsonUtil, [
    new RouteAction<ListQuestsRequestData>(
        "/client/quest/list",
        (url, requestData, sessionId, output, ct) =>
            ValueTask.FromResult(Trim(sessionId, output, profileHelper, state, logger))
    )
])
{
    private static string Trim(MongoId sessionId, string? output, ProfileHelper profileHelper, State state,
        ISptLogger<QuestListTrimRouter> logger)
    {
        if (string.IsNullOrEmpty(output)) return output ?? string.Empty;
        if (!state.Config.enable_quests || !state.Config.hide_completed_quests) return output;

        try
        {
            var pmc = profileHelper.GetPmcProfile(sessionId);
            if (pmc?.Quests == null) return output;

            var completed = new HashSet<string>(pmc.Quests
                .Where(q => q.Status == QuestStatusEnum.Success)
                .Select(q => q.QId.ToString()));
            if (completed.Count == 0) return output;

            var root = JsonNode.Parse(output);
            if (root?["data"] is not JsonArray quests) return output;

            var removed = 0;
            for (var i = quests.Count - 1; i >= 0; i--)
            {
                var q = quests[i];
                var trader = q?["traderId"]?.GetValue<string>();
                var id = q?["_id"]?.GetValue<string>();
                if (trader == QuestIds.KolyaTraderId && id != null && completed.Contains(id))
                {
                    quests.RemoveAt(i);
                    removed++;
                }
            }

            if (removed == 0) return output;
            if (state.Config.debug || state.Config.verbose_logs)
                logger.Info($"[TTC][QuestList] Hid {removed} completed Kolya quests from the Tasks list");
            return root.ToJsonString();
        }
        catch (Exception ex)
        {
            logger.Warning($"[TTC][QuestList] Could not trim quest list: {ex.Message}");
            return output;
        }
    }
}
