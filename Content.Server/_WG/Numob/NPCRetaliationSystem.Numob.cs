using Content.Server._WG.Numob;

namespace Content.Server.NPC.Systems;

/// <summary>Lets a module forgive an attacker before upstream retaliation remembers him.</summary>
public sealed partial class NPCRetaliationSystem
{
    /// <summary>Whether a module lets the attacker off (<see cref="MobForgiveAttackerEvent"/>).</summary>
    private bool WgForgiven(EntityUid uid, EntityUid attacker)
    {
        var ev = new MobForgiveAttackerEvent(uid, attacker);
        RaiseLocalEvent(ref ev);
        return ev.Forgiven;
    }
}
