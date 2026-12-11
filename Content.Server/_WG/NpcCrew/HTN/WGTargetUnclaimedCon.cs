using Content.Server.NPC.Queries.Considerations;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>
/// 1 unless another mob has claimed the target or it is being left alone (<c>MobErrandSystem.Free</c>); scored in
/// NPCUtilitySystem. A <c>MobClaimOperator</c> after the pick claims it.
/// </summary>
public sealed partial class WGTargetUnclaimedCon : UtilityConsideration;
