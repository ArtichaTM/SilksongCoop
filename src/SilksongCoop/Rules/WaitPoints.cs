using System.Collections.Generic;

namespace SilksongCoop.Rules;

/// <summary>
/// Solo takeovers that wait for the partner (4.2 a) although no arena gate closes: an FSM on an object of
/// this name, in this state, taking this event. Arenas need no entry; they are found by their gates.
/// </summary>
internal static class WaitPoints
{
    private static readonly HashSet<(string Object, string Fsm, string State, string Event)> Points =
    [
        ("Skull King", "Behaviour", "State Check", "WAKE"),
        ("Skull King", "Behaviour", "Invade Ready", "BENCHREST"),
        ("Steel Servant Scene", "Control", "Idle", "ENTER"),
        ("Garmond Fighter", "Control", "Dormant", "GARMOND START"),
        ("Churchkeeper Intro Scene", "Control", "Idle", "WOUND"),
        ("Mapper NPC", "Ring Shout", "Ready", "ALERT"),
        ("Funeral Leader", "Control", "Idle", "INTERACT"),
        ("Shrine Weaver Ability", "Inspection", "Idle", "INTERACT"),
        ("Caravan", "Quest End Sequence", "Wait", "QUEST END TRAVEL"),
        ("Snail Shamans Set", "Dialogue", "Wait For Enter", "ENTER"),
        ("Bell Beast DefeatedCentipede NPC", "Control", "Idle L", "INTERACT"),
        ("Bell Beast DefeatedCentipede NPC", "Control", "Idle R", "INTERACT"),
        ("Bell Beast DefeatedCentipede NPC", "Control", "Turn L", "INTERACT"),
        ("Bell Beast DefeatedCentipede NPC", "Control", "Turn R", "INTERACT"),
        ("Boss Scene", "Control", "Meet Ready", "ENTER"),
        ("Boss Scene", "Control", "Remeet Ready", "ENTER"),
        ("Bone Flyer Giant", "Control", "Rematch Ready", "BATTLE START"),
        ("Vampire Gnat Boss Scene", "Control", "Idle", "ENTER"),
        ("Vampire Gnat Scene", "Control", "Idle", "ENTER"),
        ("Boss Scene", "Battle Control", "Idle", "ENTER"),
        ("Boss Scene", "Battle Control", "Start Tension", "ENTER"),
        ("Boss Scene", "Control", "Encountered", "NEXT"),
        ("Boss Scene", "Control", "Speak Ready", "SPOKEN"),
        ("Zap Core Enemy", "Control", "Dormant", "ALERT"),
        ("Coral Warrior Grey", "Control", "Sleep", "WAKE"),
        ("Lace NPC Blasted Bridge", "Control", "Dormant", "ENTER"),
        ("Wake Scene", "Control", "Idle", "ENTER"),
        ("Lace NPC Citadel Meet", "Control", "Dormant", "ENTER"),
        ("thread_memory", "FSM", "Burst? Hold.", "TRUE"),
        ("Mapper Spar NPC", "Dialogue", "Ask", "YES"),
        ("Seth", "Control", "Dormant", "ENTER"),
        ("Seth", "Control", "Rest Idle", "WAKE"),
        ("Pinstress Boss", "Control", "Idle", "START BATTLE"),
        ("Song Knight BattleEncounter", "Control", "Sleeping", "INTERACT"),
        ("DJ Get Sequence", "DJ Get Sequence", "Playing Wait", "FINISHED"),
        ("Mapper Master NPC", "Dialogue", "Idle", "INTERACT"),
        ("Boss Scene", "Control", "In Range", "NEEDOLIN"),
        ("Enclave Caretaker FirstMeet", "Dialogue", "Meet Ready", "ENTER"),
        ("door_cutsceneEndLaceTower", "Travel Control", "Pause", "FINISHED"),
        ("Doctor Fly", "Dialogue", "Idle", "ENTER"),
        ("Travel Sequence Control", "Sequence", "Idle", "FAKE BENCH SIT"),
        ("entrance_door", "FSM", "Wait For Trigger", "ENTER"),
        ("explode_floor_battle", "Control", "Idle", "STRIKE"),
    ];

    public static bool Waits(string objectName, string fsm, string state, string fsmEvent) =>
        Points.Contains((objectName, fsm, state, fsmEvent));
}
