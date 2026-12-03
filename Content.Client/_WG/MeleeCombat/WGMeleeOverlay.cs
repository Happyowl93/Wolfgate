using System.Numerics;
using Content.Shared._WG.MeleeCombat;
using Content.Shared.Weapons.Melee;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._WG.MeleeCombat;

/// <summary>
/// Telegraphs melee states under each fighter: a blue arc for a raised guard, a red wedge the size of the heavy blow's
/// real reach and arc that grows as it winds up, deepens once committed and gains a bright rim once too late to feint,
/// edged in the colour of its attack mode, and one status ring:
/// orange while exposed, else dashed purple while vulnerable, else gold while a riposte is ready.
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
    private static readonly Color ExposedColor = Color.FromHex("#ff9a2e").WithAlpha(0.6f);
    private static readonly Color RiposteColor = Color.FromHex("#ffd75e").WithAlpha(0.8f);
    private static readonly Color VulnerableColor = Color.FromHex("#b05cff").WithAlpha(0.6f);

    private const float Radius = 0.75f;

    /// <summary>Narrowest wedge drawn, so a thrusting weapon's single-target heavy still shows.</summary>
    private const float MinWindupArc = 10f;
    private const int Segments = 16;
    private const int Dashes = 12;

    private readonly Vector2[] _vertices = new Vector2[Segments + 3];
    private readonly Vector2[] _dashes = new Vector2[Dashes * 2];
    private readonly Vector2[] _band = new Vector2[(Segments + 1) * 2];

    /// <summary>Gap and width of the mode-coloured band just past a heavy wedge's edge.</summary>
    private const float ModeBandGap = 0.03f;
    private const float ModeBandWidth = 0.08f;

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
            if (!combatant.Guarding && combatant.WindupWeapon == null && !riposte || xform.MapID != args.MapId)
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

            if (combatant.WindupWeapon is { } windup)
            {
                // The heavy blow sweeps the weapon's own arc out to its reach.
                var melee = _entities.GetComponentOrNull<MeleeWeaponComponent>(windup);
                var arc = MathF.Max((float) (melee?.Angle.Degrees ?? 60.0), MinWindupArc);
                var radius = (melee?.Range ?? 1.5f) * (0.3f + 0.7f * _combat.WindupShare(combatant));
                var fill = _combat.Committed(uid, combatant, windup) ? CommittedColor : WindupColor;
                DrawWedge(handle, position, rotation, arc, radius, fill);
                if (_combat.FeintLocked(uid, combatant, windup))
                    DrawWedgeOutline(handle, position, rotation, arc, radius, CommittedRimColor);

                // The mode tells the defender what is coming: a Sunder is one to dodge, not guard.
                var modeColor = _combat.CurrentMode(uid, windup).Color.WithAlpha(0.9f);
                DrawArcBand(handle, position, rotation, arc, radius + ModeBandGap, radius + ModeBandGap + ModeBandWidth,
                    modeColor);
            }

            // Only the most pressing status: an exposed or vulnerable ring hides the riposte one.
            if (riposte && !(_entities.TryGetComponent<WGMeleeStatusComponent>(uid, out var own) &&
                             (now < own.ExposedUntil || now < own.VulnerableUntil)))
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
            else
                DrawDashedCircle(handle, position, Radius * 0.6f, VulnerableColor);
        }
    }

    /// <summary>A ring of short dashes, so it reads apart from the solid rings by shape as well as colour.</summary>
    private void DrawDashedCircle(DrawingHandleWorld handle, Vector2 center, float radius, Color color)
    {
        var step = MathF.Tau / Dashes;
        for (var i = 0; i < Dashes; i++)
        {
            var from = new Angle(step * i);
            var to = new Angle(step * (i + 0.5f));
            _dashes[i * 2] = center + from.ToWorldVec() * radius;
            _dashes[i * 2 + 1] = center + to.ToWorldVec() * radius;
        }

        handle.DrawPrimitives(DrawPrimitiveTopology.LineList, _dashes, color);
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

    /// <summary>A thin curved strip along a wedge's arc, between two radii.</summary>
    private void DrawArcBand(DrawingHandleWorld handle, Vector2 center, Angle facing, float arcDegrees, float inner,
        float outer, Color color)
    {
        var half = MathHelper.DegreesToRadians(arcDegrees) / 2f;
        for (var i = 0; i <= Segments; i++)
        {
            var direction = (facing + new Angle(-half + 2f * half * i / Segments)).ToWorldVec();
            _band[i * 2] = center + direction * inner;
            _band[i * 2 + 1] = center + direction * outer;
        }

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleStrip, _band, color);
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
