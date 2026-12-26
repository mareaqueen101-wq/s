using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Objects;

namespace RSBot.Training.Bundle.Attack;

internal class AttackBundle : IBundle
{
    /// <summary>
    ///     The last tick count for checking func call
    /// </summary>
    private long _lastTick = Kernel.TickCount64;

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke()
    {
        var area = Container.Bot.Area;
        Invoke(area.Position, area.Radius);
    }

    /// <summary>
    ///     Invokes attack logic using the Skills tab and Advanced options bounded to the given area.
    /// </summary>
    public void Invoke(Position areaCenter, int areaRadius)
    {
        if (Game.SelectedEntity == null || !Game.Player.CanAttack)
            return;

        if (Game.SelectedEntity.IsBehindObstacle)
        {
            Log.Debug("Deselecting entity because it moved behind an obstacle!");

            if (Game.Player.InAction)
                SkillManager.CancelAction();

            Game.SelectedEntity?.TryDeselect();
            Game.SelectedEntity = null;

            return;
        }

        bool dontFollowMobs = PlayerConfig.Profile.Training.DontFollowMobs;
        var outOfArea =
            areaCenter.Region.Id != 0 && Game.SelectedEntity.Movement.Source.DistanceTo(areaCenter) > areaRadius;
        if (dontFollowMobs && outOfArea)
        {
            Log.Debug("Deselecting entity because it moved far away from training area!");

            if (Game.Player.InAction)
                SkillManager.CancelAction();

            Game.SelectedEntity?.TryDeselect();
            Game.SelectedEntity = null;

            double distance = Game.Player.Position.DistanceTo(areaCenter);
            bool hasCollision = Game.Player.Position.HasCollisionBetween(areaCenter);

            if (distance > areaRadius && !hasCollision)
                Game.Player.MoveTo(areaCenter, false);

            return;
        }

        if (
            SkillManager.ImbueSkill != null
            && !Game.Player.State.HasActiveBuff(SkillManager.ImbueSkill, out _)
            && SkillManager.ImbueSkill.CanBeCasted
        )
            SkillManager.ImbueSkill.Cast(buff: true);

        if (Kernel.TickCount64 - _lastTick < 500)
            return;

        _lastTick = Kernel.TickCount64;

        //if (Game.Player.InAction && !SkillManager.IsLastCastedBasic)
        //  return;

        var useTeleportSkill = PlayerConfig.Profile.Skills.UseTeleportSkill;
        if (useTeleportSkill && CastTeleportation())
            return;

        //var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var skill = SkillManager.GetNextSkill();

        //Log.Debug($"Getnextskill: {stopwatch.ElapsedMilliseconds} Action:{Game.Player.InAction} Entity:{Game.SelectedEntity != null} LA:{SkillManager.IsLastCastedBasic} Skill:{skill}");

        if (!Game.Player.InAction)
            Log.Status("Attacking");

        if (skill == null)
        {
            if (Game.Player.InAction)
                return;

            if (PlayerConfig.Profile.Skills.UseDefaultAttack)
                SkillManager.CastAutoAttack();

            return;
        }

        if (Game.Player.InAction && SkillManager.IsLastCastedBasic)
            SkillManager.CancelAction();

        var uniqueId = Game.SelectedEntity?.UniqueId;
        if (uniqueId == null)
            return;

        skill?.Cast(uniqueId.Value);
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        //Nothing to do here
    }

    public void Stop()
    {
        //Nothing to do
    }

    /// <summary>
    ///     Casts the teleportation skill if it's set up.
    /// </summary>
    /// <returns></returns>
    private bool CastTeleportation()
    {
        if (SkillManager.TeleportSkill?.CanBeCasted != true || Game.SelectedEntity?.State.LifeState != LifeState.Alive)
            return false;

        var distanceToMonster = Game.SelectedEntity?.DistanceToPlayer;
        var availableDistance = SkillManager.TeleportSkill.Record.Params[3] / 10;

        if (availableDistance <= 0)
        {
            Log.Warn("The selected teleportation skill does not have a distance. Is this really a teleport skill?");
        }
        else
        {
            var distanceAfterCasting = distanceToMonster - availableDistance;
            if (distanceAfterCasting < 0)
                distanceAfterCasting *= -1;

            if (distanceAfterCasting < distanceToMonster)
            {
                SkillManager.TeleportSkill.CastAt(Game.SelectedEntity.Position);

                Log.Debug(
                    $"Used teleportation skill [{SkillManager.TeleportSkill.Record.GetRealName()}] (before: {distanceToMonster}m, after: {distanceAfterCasting}m, traveled: {availableDistance}m)"
                );

                return true;
            }
        }

        return false;
    }
}
