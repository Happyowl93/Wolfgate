using System.Numerics;
using Content.Shared._WG.MeleeCombat;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._WG.MeleeCombat;

/// <summary>
/// Telegraphs melee states under each fighter: a blue arc for a raised guard, a teal outline for a dropped-guard bait,
/// a red wedge that fills as a heavy blow winds up and gains a bright rim once it's committed, a gold ring while a
/// riposte is ready, an orange ring while exposed and a purple one while vulnerable.
/// </summary>
public sealed class WGMeleeOverlay : Overlay
{
    private readonly IEntityManager _entities;
    private readonly IGameTiming _timing;
    private readonly SharedTransformSystem _transform;
    private readonly WGMeleeCombatSystem _combat;

    private static readonly Color GuardColor = Color.FromHex("#4fa3ff").WithAlpha(0.35f);
    private static readonly Color ParryColor = Color.FromHex("#bfe0ff").WithAlpha(0.55f);
    private static readonly Color WindupColor = Color.FromHex("#ff4040").WithAlpha(0.4f);
    private static readonly Color CommittedColor = Color.FromHex("#ff2020").WithAlpha(0.55f);
    private static readonly Color CommittedRimColor = Color.FromHex("#ffe0d0").WithAlpha(0.9f);
    private static readonly Color BaitColor = Color.FromHex("#5fe0c0").WithAlpha(0.8f);
    private static readonly Color ExposedColor = Color.FromHex("#ff9a2e").WithAlpha(0.6f);
    private static readonly Color RiposteColor = Color.FromHex("#ffd75e").WithAlpha(0.8f);
    private static readonly Color VulnerableColor = Color.FromHex("#b05cff").WithAlpha(0.6f);

    private const float Radius = 0.75f;
    private const float WindupArc = 70f;
    private const int Segments = 16;

    private readonly Vector2[] _vertices = new Vector2[Segments + 3];

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    public WGMeleeOverlay(IEntityManager entities, IGameTiming timing, SharedTransformSystem transform,
        WGMeleeCombatSystem combat)
    {
        _entities = entities;
        _timing = timing;
        _transform = transform;
        _combat = combat;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.MapId == MapId.Nullspace)
            return;

        var handle = args.WorldHandle;
        var now = _timing.CurTime;
        var bounds = args.WorldAABB.Enlarged(2f);

        var fighters = _entities.EntityQueryEnumerator<WGMeleeCombatantComponent, TransformComponent>();
        while (fighters.MoveNext(out var uid, out var combatant, out var xform))
        {
            var riposte = now < combatant.RiposteUntil;
            var bait = now < combatant.BaitUntil;
            if (!combatant.Guarding && combatant.WindupWeapon == null && !riposte && !bait || xform.MapID != args.MapId)
                continue;

            var (position, rotation) = _transform.GetWorldPositionRotation(xform);
            if (!bounds.Contains(position))
                continue;

            if (combatant.Guarding)
            {
                var arc = _combat.Stat(uid, _combat.HeldWeapon(uid), WGMeleeStat.GuardArc);
                var color = now < combatant.ParryWindowEnd ? ParryColor : GuardColor;
                DrawWedge(handle, position, rotation, arc, Radius, color);
            }

            if (bait)
            {
                var arc = _combat.Stat(uid, _combat.HeldWeapon(uid), WGMeleeStat.GuardArc);
                DrawWedgeOutline(handle, position, rotation, arc, Radius, BaitColor);
            }

            if (combatant.WindupWeapon is { } windup)
            {
                var share = _combat.WindupShare(combatant);
                var radius = Radius * (0.3f + 0.7f * share);
                if (share < _combat.Stat(uid, windup, WGMeleeStat.WindupCommitShare))
                {
                    DrawWedge(handle, position, rotation, WindupArc, radius, WindupColor);
                }
                else
                {
                    DrawWedge(handle, position, rotation, WindupArc, radius, CommittedColor);
                    DrawWedgeOutline(handle, position, rotation, WindupArc, radius, CommittedRimColor);
                }
            }

            if (riposte)
                handle.DrawCircle(position, Radius * 0.45f, RiposteColor, false);
        }

        var statuses = _entities.EntityQueryEnumerator<WGMeleeStatusComponent, TransformComponent>();
        while (statuses.MoveNext(out _, out var status, out var xform))
        {
            var exposed = now < status.ExposedUntil;
            var vulnerable = now < status.VulnerableUntil;
            if (!exposed && !vulnerable || xform.MapID != args.MapId)
                continue;

            var position = _transform.GetWorldPosition(xform);
            if (!bounds.Contains(position))
                continue;

            if (exposed)
                handle.DrawCircle(position, Radius * 0.6f, ExposedColor, false);
            if (vulnerable)
                handle.DrawCircle(position, Radius * 0.7f, VulnerableColor, false);
        }
    }

    private void DrawWedge(DrawingHandleWorld handle, Vector2 center, Angle facing, float arcDegrees, float radius,
        Color color)
    {
        FillVertices(center, facing, arcDegrees, radius);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, _vertices.AsSpan(0, Segments + 2), color);
    }

    private void DrawWedgeOutline(DrawingHandleWorld handle, Vector2 center, Angle facing, float arcDegrees,
        float radius, Color color)
    {
        FillVertices(center, facing, arcDegrees, radius);
        _vertices[Segments + 2] = center;
        handle.DrawPrimitives(DrawPrimitiveTopology.LineStrip, _vertices, color);
    }

    /// <summary>The wedge's centre, then its arc from one edge to the other.</summary>
    private void FillVertices(Vector2 center, Angle facing, float arcDegrees, float radius)
    {
        var half = MathHelper.DegreesToRadians(arcDegrees) / 2f;
        _vertices[0] = center;
        for (var i = 0; i <= Segments; i++)
        {
            var angle = facing + new Angle(-half + 2f * half * i / Segments);
            _vertices[i + 1] = center + angle.ToWorldVec() * radius;
        }
    }
}
