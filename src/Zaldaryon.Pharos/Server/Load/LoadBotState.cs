using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

internal sealed class LoadBotState
{
    private readonly ServerTestPlayer _player;
    private readonly BotBehaviour _behaviour;
    private readonly PropertyRandom _random;
    private Vec3d? _destination;
    private BlockPos? _pendingContainer;
    private BlockPos? _pendingTarget;
    private int _nextActionTick;

    public LoadBotState(ServerTestPlayer player, BotBehaviour behaviour, PropertyRandom random)
    {
        _player = player;
        _behaviour = behaviour;
        _random = random;
        _nextActionTick = random.NextInt32(0, 7);
    }

    public void Advance(EmbeddedServerHost host, int tick, LoadActionCounts counts)
    {
        if (_pendingContainer is { } pending)
        {
            _player.Bot.QueueBlockUseForLoad(pending, EnumHandInteractNw.StopBlockUse);
            _pendingContainer = null;
            counts.Sent++;
            _nextActionTick = tick + NextInterval();
            return;
        }

        switch (_behaviour.Action)
        {
            case LoadBotAction.Wander:
                Wander(host, counts);
                return;
            case LoadBotAction.Mine:
                Mine(host, tick, counts);
                return;
            case LoadBotAction.Build:
                Build(host, tick, counts);
                return;
            case LoadBotAction.Chat:
                Chat(host, tick, counts);
                return;
            case LoadBotAction.OpenContainer:
                OpenContainer(host, tick, counts);
                return;
            case LoadBotAction.AttackEntity:
                AttackEntity(host, tick, counts);
                return;
            default:
                throw new InvalidOperationException($"Unknown load behavior {_behaviour.Action}.");
        }
    }

    private void Wander(EmbeddedServerHost host, LoadActionCounts counts)
    {
        if (_destination is null || Distance(_player.Entity!.Pos.XYZ, _destination) <= 0.25)
            _destination = NextDestination();
        Move(host, _destination, counts);
    }

    private void Mine(EmbeddedServerHost host, int tick, LoadActionCounts counts)
    {
        if (_pendingTarget is null && tick >= _nextActionTick)
        {
            _pendingTarget = FindSolidBlock(host);
            if (_pendingTarget is null)
            {
                counts.Skipped++;
                _nextActionTick = tick + NextInterval();
            }
        }

        if (_pendingTarget is not { } target) return;
        if (host.RunOnGameThread(() => host.Api.World.BlockAccessor.GetBlock(target).BlockId == 0))
        {
            _pendingTarget = null;
            counts.Skipped++;
            _nextActionTick = tick + NextInterval();
            return;
        }

        Vec3d center = new(target.X + 0.5, target.Y + 0.5, target.Z + 0.5);
        if (Distance(_player.Entity!.Pos.XYZ, center) > 4.25)
        {
            Move(host, center, counts);
            return;
        }

        if (_player.Bot.QueueBreakBlockForLoad(target)) counts.Sent++;
        else counts.Skipped++;
        _pendingTarget = null;
        _nextActionTick = tick + NextInterval();
    }

    private void Build(EmbeddedServerHost host, int tick, LoadActionCounts counts)
    {
        if (_pendingTarget is null && tick >= _nextActionTick)
        {
            _pendingTarget = FindPlacement(host);
            if (_pendingTarget is null)
            {
                counts.Skipped++;
                _nextActionTick = tick + NextInterval();
            }
        }

        if (_pendingTarget is not { } target) return;
        Vec3d center = new(target.X + 0.5, target.Y + 0.5, target.Z + 0.5);
        if (Distance(_player.Entity!.Pos.XYZ, center) > 4.25)
        {
            Move(host, center, counts);
            return;
        }

        if (_player.Bot.QueuePlaceBlockForLoad(target)) counts.Sent++;
        else counts.Skipped++;
        _pendingTarget = null;
        _nextActionTick = tick + NextInterval();
    }

    private void Chat(EmbeddedServerHost host, int tick, LoadActionCounts counts)
    {
        Wander(host, counts);
        if (tick < _nextActionTick) return;
        _player.Bot.QueueChatForLoad(_behaviour.Value!);
        counts.Sent++;
        _nextActionTick = tick + NextInterval();
    }

    private void OpenContainer(EmbeddedServerHost host, int tick, LoadActionCounts counts)
    {
        if (_pendingTarget is null && tick >= _nextActionTick)
        {
            _pendingTarget = FindContainer(host);
            if (_pendingTarget is null)
            {
                counts.Skipped++;
                _nextActionTick = tick + NextInterval();
            }
        }

        if (_pendingTarget is not { } target) return;
        Vec3d center = new(target.X + 0.5, target.Y + 0.5, target.Z + 0.5);
        if (Distance(_player.Entity!.Pos.XYZ, center) > 4.25)
        {
            Move(host, center, counts);
            return;
        }

        _player.Bot.QueueBlockUseForLoad(target, EnumHandInteractNw.StartBlockUse);
        _pendingContainer = LoadArea.Copy(target);
        _pendingTarget = null;
        counts.Sent++;
        _nextActionTick = tick + NextInterval();
    }

    private void AttackEntity(EmbeddedServerHost host, int tick, LoadActionCounts counts)
    {
        if (tick < _nextActionTick)
        {
            Wander(host, counts);
            return;
        }

        _nextActionTick = tick + NextInterval();
        Entity? target = host.RunOnGameThread(() => ((IServerWorldAccessor)host.Server).LoadedEntities.Values
            .Where(entity => entity is EntityAgent && entity is not EntityPlayer && entity.Alive)
            .Where(entity => Distance(_player.Entity!.Pos.XYZ, entity.Pos.XYZ) <= 4.25)
            .OrderBy(entity => entity.EntityId)
            .FirstOrDefault());
        if (target is null)
        {
            counts.Skipped++;
            Wander(host, counts);
            return;
        }

        _player.Bot.QueueAttackForLoad(target);
        counts.Sent++;
    }

    private void Move(EmbeddedServerHost host, Vec3d destination, LoadActionCounts counts)
    {
        if (_player.Bot.QueueWalkStep(destination, speed: 3, out Vec3d? next) && next is not null)
        {
            counts.Sent++;
            return;
        }

        counts.Skipped++;
        _destination = null;
        _pendingTarget = null;
    }

    private BlockPos? FindSolidBlock(EmbeddedServerHost host)
    {
        return host.RunOnGameThread(() =>
        {
            for (int attempt = 0; attempt < 32; attempt++)
            {
                BlockPos candidate = NextBlockPosition();
                if (host.Api.World.BlockAccessor.GetBlock(candidate).BlockId != 0) return candidate;
            }

            return null;
        });
    }

    private BlockPos? FindPlacement(EmbeddedServerHost host)
    {
        LoadArea area = _behaviour.Area;
        if (area.Height < 2) return null;
        return host.RunOnGameThread(() =>
        {
            for (int attempt = 0; attempt < 32; attempt++)
            {
                int x = _random.NextInt32(area.MinValue.X, area.MaxValue.X);
                int y = _random.NextInt32(area.MinValue.Y + 1, area.MaxValue.Y);
                int z = _random.NextInt32(area.MinValue.Z, area.MaxValue.Z);
                BlockPos candidate = area.Position(x, y, z);
                if (host.Api.World.BlockAccessor.GetBlock(candidate).BlockId != 0) continue;
                if (host.Api.World.BlockAccessor.GetBlock(candidate.AddCopy(0, -1, 0)).BlockId == 0) continue;
                return candidate;
            }

            return null;
        });
    }

    private BlockPos? FindContainer(EmbeddedServerHost host)
    {
        return host.RunOnGameThread(() =>
        {
            for (int attempt = 0; attempt < 32; attempt++)
            {
                BlockPos candidate = NextBlockPosition();
                if (host.Api.World.BlockAccessor.GetBlockEntity(candidate) is IBlockEntityContainer) return candidate;
            }

            return null;
        });
    }

    private BlockPos NextBlockPosition()
    {
        LoadArea area = _behaviour.Area;
        return area.Position(
            _random.NextInt32(area.MinValue.X, area.MaxValue.X),
            _random.NextInt32(area.MinValue.Y, area.MaxValue.Y),
            _random.NextInt32(area.MinValue.Z, area.MaxValue.Z));
    }

    private Vec3d NextDestination()
    {
        LoadArea area = _behaviour.Area;
        int x = _random.NextInt32(area.MinValue.X, area.MaxValue.X);
        int z = _random.NextInt32(area.MinValue.Z, area.MaxValue.Z);
        return new Vec3d(x + 0.5, area.MinValue.Y + 1, z + 0.5);
    }

    private int NextInterval() => _random.NextInt32(8, 16);

    private static double Distance(Vec3d left, Vec3d? right) => right is null
        ? double.PositiveInfinity
        : Math.Sqrt(Math.Pow(left.X - right.X, 2) + Math.Pow(left.Y - right.Y, 2) + Math.Pow(left.Z - right.Z, 2));
}
