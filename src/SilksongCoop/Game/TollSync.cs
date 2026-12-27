using System.Linq;
using HutongGames.PlayMaker;
using SilksongCoop.Net;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// Pay-to-unlock machines (bell bench tolls, Bellway stations, tubes, map machines, Pilgrim's Rest door;
/// marks 2/3, 5, 7.040), 3.2 a: only the payer pays. Their <c>PlayMakerNPC</c> keeps them out of
/// <see cref="EnemySync"/>, so the payment is sent here and the partner's machine opens too.
/// </summary>
internal sealed class TollSync(Coop coop) : Module(coop)
{
    public const string UnlockFsm = "Unlock Behaviour";
    private const string PromptState = "Prompt";
    private const string DishTollState = "Dish Toll";
    private const string IdleState = "Inert";
    private const string DoorIdleState = "Idle";
    private const string DoorEnteringState = "Entering";
    private const string DropAnim = "Drop";
    private const string UnlockedEvent = "ACTIVATED";

    public override void Register(Session session) => session.On(MessageType.TollPaid, OnPartnerPaid);

    /// <summary>Paid here: the prompt's FINISHED leads out of it (CANCEL is a refusal).</summary>
    public void OnSwitch(Fsm fsm, FsmState toState)
    {
        if (fsm.Name != UnlockFsm || !Coop.Rooms.PartnerHere)
        {
            return;
        }
        string? from = fsm.ActiveStateName;
        bool paid = (from == PromptState || from == DishTollState)
            && Target(fsm, from, FsmEvent.Finished.Name) == toState.Name;
        if (!paid || !Coop.Rooms.Holds(fsm.GameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(fsm.GameObject);
        Session?.Send(MessageType.TollPaid, w => w.Int(room).Int(id));
        Coop.Log.LogInfo($"toll paid at {fsm.GameObject.name}; unlocking the partner's");
    }

    private void OnPartnerPaid(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        if (room != Coop.Rooms.CurrentHash)
        {
            return;
        }
        PlayMakerFSM? machine = Object.FindObjectsByType<PlayMakerFSM>(FindObjectsSortMode.None)
            .FirstOrDefault(fsm => fsm.FsmName == UnlockFsm && EnemySync.IdOf(fsm.gameObject) == id);
        if (machine is null)
        {
            Coop.Log.LogWarning($"partner paid a toll ({id:x8}) not found here");
            return;
        }
        if (machine.ActiveStateName == IdleState
            && Target(machine.Fsm, IdleState, UnlockedEvent) is { } unlocked)
        {
            machine.SetState(unlocked);
            Coop.Hints.Show($"{Coop.Partner.Name} paid the toll");
            return;
        }
        if (machine.ActiveStateName == DoorIdleState && OpenTollDoor(machine))
        {
            Coop.Hints.Show($"{Coop.Partner.Name} paid the toll");
            return;
        }
        // Mid-prompt here too: the save flag arrives anyway and the next room load shows it unlocked.
        string state = machine.ActiveStateName;
        Coop.Log.LogWarning($"partner paid {machine.name}; ours is in {state}, left alone");
    }

    /// <summary>
    /// Pilgrim's Rest toll door (7.040): Entering hides the prompt and enables the animator, Inert unlocks
    /// the TransitionPoint without Keep Open Range closing the door before the partner walks over.
    /// </summary>
    private static bool OpenTollDoor(PlayMakerFSM machine)
    {
        Fsm fsm = machine.Fsm;
        if (!fsm.HasState(DishTollState) || !fsm.HasState(DoorEnteringState) || !fsm.HasState(IdleState))
        {
            return false;
        }
        machine.SetState(DoorEnteringState);
        machine.GetComponent<Animator>()?.Play(DropAnim);
        machine.SetState(IdleState);
        return true;
    }

    private static string? Target(Fsm fsm, string state, string eventName) =>
        fsm.GetState(state)?.Transitions.FirstOrDefault(t => t.EventName == eventName)?.ToState;
}
