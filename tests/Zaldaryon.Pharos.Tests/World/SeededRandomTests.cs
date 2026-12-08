using System.Reflection;
using PharosHookMod;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Xunit;
using Zaldaryon.Pharos.Tests.XUnit;
using Zaldaryon.Pharos.World;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.XUnit.Execution;

namespace Zaldaryon.Pharos.Tests.World;

/// <summary>Seed derivation, in-place re-seeding and the code scan, without booting the game.</summary>
[Collection(SeededRandomCollection.Name)]
public class SeededRandomUnitTests
{
    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    [Fact]
    public void TheDefaultSeed_IsAStableNonNegativeHashOfTheName()
    {
        // The FNV-1a 64 test vector.
        Assert.Equal(0xaf63dc4c8601ec8cUL, SeededAttribute.Fnv64("a"));

        int seed = SeededAttribute.SeedFor("My.Tests.Grass_DropsSeeds");
        Assert.Equal(seed, SeededAttribute.SeedFor("My.Tests.Grass_DropsSeeds"));
        Assert.InRange(seed, 0, int.MaxValue);
        Assert.NotEqual(seed, SeededAttribute.SeedFor("My.Tests.Grass_DropsSeeds(2)"));
    }

    [Fact]
    public void TheoryArguments_AreFormattedUnderTheInvariantCulture()
    {
        MethodInfo method = typeof(Samples).GetMethod(nameof(Samples.Row))!;
        System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal($"{typeof(Samples).FullName}.Row(1.5, \"x\", null)", ScenarioRandomSeed.TestName(typeof(Samples), method, [1.5, "x", null]));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void TheSeed_ComesFromTheVariable_ThenTheMethod_TheClass_AndTheName()
    {
        static string? None(string _) => null;
        MethodInfo fixedSeed = typeof(Samples).GetMethod(nameof(Samples.FixedSeed))!;
        MethodInfo hashed = typeof(Samples).GetMethod(nameof(Samples.Hashed))!;
        MethodInfo onClass = typeof(SeededClass).GetMethod(nameof(SeededClass.Plain))!;
        MethodInfo plain = typeof(Samples).GetMethod(nameof(Samples.Plain))!;

        Assert.Equal(new ScenarioRandomSeed(1234, "[Seeded] on the method"), ScenarioRandomSeed.Resolve(typeof(Samples), fixedSeed, null, None));
        Assert.Equal(new ScenarioRandomSeed(77, "[Seeded] on the class"), ScenarioRandomSeed.Resolve(typeof(SeededClass), onClass, null, None));
        Assert.Equal(SeededAttribute.SeedFor($"{typeof(Samples).FullName}.Hashed"), ScenarioRandomSeed.Resolve(typeof(Samples), hashed, null, None)!.Seed);
        Assert.Null(ScenarioRandomSeed.Resolve(typeof(Samples), plain, null, None));

        Assert.Equal(new ScenarioRandomSeed(42, "PHAROS_RANDOM_SEED"), ScenarioRandomSeed.Resolve(typeof(Samples), fixedSeed, null, _ => " 42 "));
        Assert.Null(ScenarioRandomSeed.Resolve(typeof(Samples), plain, null, _ => "42"));
        Assert.NotNull(ScenarioRandomSeed.Resolve(typeof(Samples), fixedSeed, null, _ => "forty-two")!.Error);

        Assert.Equal($"Random seed: 1234 ([Seeded] on the method). Replay it with PHAROS_RANDOM_SEED=1234.{Environment.NewLine}",
            ScenarioRandomSeed.Resolve(typeof(Samples), fixedSeed, null, None)!.OutputLine);
    }

    [Fact]
    public void Streams_DependOnTheSeedAndTheKey()
    {
        Assert.Equal(RandomStreams.Mix(1, "a"), RandomStreams.Mix(1, "a"));
        Assert.NotEqual(RandomStreams.Mix(1, "a"), RandomStreams.Mix(1, "b"));
        Assert.NotEqual(RandomStreams.Mix(1, "a"), RandomStreams.Mix(2, "a"));
    }

    [Fact]
    public void StaticGenerators_AreReseededInPlace_AndPutBack()
    {
        Assert.True(RandomReseeder.Available);
        object owner = new();
        FieldInfo[] fields = [.. new[] { nameof(Statics.Plain), nameof(Statics.ReadOnly), nameof(Statics.Locked), nameof(Statics.Normal) }
            .Select(n => typeof(Statics).GetField(n, AnyStatic)!)];
        Random[] instances = [.. fields.Select(f => (Random)f.GetValue(null)!)];
        Random plainTwin = new(5);
        Assert.Equal(plainTwin.Next(), Statics.Plain.Next());

        StaticRandomSeeding.SeedFields(owner, 1234, fields);
        try
        {
            for (int i = 0; i < fields.Length; i++)
            {
                Assert.Same(instances[i], fields[i].GetValue(null));
                Random expected = (Random)Activator.CreateInstance(instances[i].GetType(), RandomStreams.Mix(1234, "static:" + RandomCode.Member(fields[i])))!;
                Assert.Equal(Draw(expected), Draw(instances[i]));
            }

            Assert.Equal(4, StaticRandomSeeding.Log!.SeededList().Count);
            Assert.All(StaticRandomSeeding.Log.SeededList(), s => Assert.Equal("in place", s.How));
        }
        finally
        {
            StaticRandomSeeding.Release(new object());
            Assert.Same(owner, StaticRandomSeeding.Owner);
            StaticRandomSeeding.Release(owner);
        }

        Assert.Null(StaticRandomSeeding.Owner);
        // The original goes on as if the test had drawn nothing from it.
        Assert.Equal(plainTwin.Next(), Statics.Plain.Next());
    }

    [Fact]
    public void SeedingTwice_StillPutsBackTheOriginal()
    {
        FieldInfo field = typeof(Statics).GetField(nameof(Statics.Twice), AnyStatic)!;
        Random twin = new(9);
        StaticRandomSeeding.SeedFields(this, 1, [field]);
        StaticRandomSeeding.SeedFields(this, 2, [field]);
        Assert.Equal(Draw(new Random(RandomStreams.Mix(2, "static:" + RandomCode.Member(field)))), Draw(Statics.Twice));
        StaticRandomSeeding.RestoreAll();
        Assert.Equal(Draw(twin), Draw(Statics.Twice));
    }

    [Fact]
    public void AThreadLocal_IsReplacedWithPerThreadStreams_AndPutBack()
    {
        FieldInfo field = typeof(Statics).GetField(nameof(Statics.PerThread), AnyStatic)!;
        ThreadLocal<Random> original = Statics.PerThread;
        StaticRandomSeeding.SeedFields(this, 7, [field]);
        try
        {
            Assert.NotSame(original, Statics.PerThread);
            int[] First(string name)
            {
                int[] values = [];
                Thread thread = new(() => values = Draw(Statics.PerThread.Value!)) { Name = name };
                thread.Start();
                thread.Join();
                return values;
            }

            string key = "static:" + RandomCode.Member(field);
            Assert.Equal(Draw(new Random(RandomStreams.Mix(7, key + "@one"))), First("one"));
            Assert.NotEqual(First("one"), First("two"));
            Assert.Equal("per thread", Assert.Single(StaticRandomSeeding.Log!.SeededList()).How);
        }
        finally
        {
            StaticRandomSeeding.RestoreAll();
        }

        Assert.Same(original, Statics.PerThread);
    }

    [Fact]
    public void AThreadStaticField_IsSeededOnTheCallingThreadOnly()
    {
        FieldInfo field = typeof(Statics).GetField(nameof(Statics.ThisThread), AnyStatic)!;
        SeedingLog log = new();
        RandomFields.Seed(field, null, "k", 3, log, fillNull: true);
        Assert.Equal(Draw(new Random(RandomStreams.Mix(3, "k"))), Draw(Statics.ThisThread!));

        Random? elsewhere = new Random(0);
        Thread thread = new(() => elsewhere = Statics.ThisThread);
        thread.Start();
        thread.Join();
        Assert.Null(elsewhere);

        foreach (Action undo in log.UndoHere()) undo();
        Assert.Null(Statics.ThisThread);
    }

    [Fact]
    public void TheStaticScan_SortsFieldsByHowTheyCanBeSeeded()
    {
        RandomCode.StaticFieldSet set = RandomCode.StaticFields(typeof(Statics).Assembly);
        Assert.Contains(set.Shared, f => f.DeclaringType == typeof(Statics) && f.Name == nameof(Statics.ReadOnly));
        Assert.Contains(set.Shared, f => f.DeclaringType == typeof(Statics) && f.Name == nameof(Statics.PerThread));
        Assert.Contains(set.PerThread, f => f.DeclaringType == typeof(Statics) && f.Name == nameof(Statics.ThisThread));
        Assert.Contains(set.Unseedable, u => u.Member.Contains("GenericHolder", StringComparison.Ordinal));
    }

    [Fact]
    public void ASubclassThatDrawsByItself_IsMarked()
    {
        Assert.Null(RandomReseeder.OverrideNote(typeof(Random)));
        Assert.Null(RandomReseeder.OverrideNote(typeof(ThreadSafeRandom)));
        Assert.Null(RandomReseeder.OverrideNote(typeof(NormalRandom)));
        Assert.Contains("overrides Next", RandomReseeder.OverrideNote(typeof(OwnRandom)));
    }

    [Fact]
    public void TheCodeScan_ReportsGeneratorsMadeInsideMethods()
    {
        IReadOnlyList<UnseededRandom> unseeded = RandomCode.FactsOf(typeof(Creators).Assembly).Unseeded;
        string creators = typeof(Creators).FullName!;

        Assert.Contains(unseeded, u => u.Member == $"{creators}.NoSeed" && u.Reason.Contains("with no seed", StringComparison.Ordinal));
        Assert.Contains(unseeded, u => u.Member == $"{creators}.FromTicks" && u.Reason.Contains("Environment.TickCount", StringComparison.Ordinal));
        Assert.Contains(unseeded, u => u.Member == $"{creators}.FromGuid" && u.Reason.Contains("Guid.NewGuid", StringComparison.Ordinal));
        Assert.Contains(unseeded, u => u.Member == $"{creators}.InALambda" && u.Reason.Contains("with no seed", StringComparison.Ordinal));
        Assert.Contains(unseeded, u => u.Member == $"{creators}.held" && u.Reason.Contains("does not reach", StringComparison.Ordinal));
        Assert.Contains(unseeded, u => u.Member == $"{creators}.Lazy" && u.Reason.Contains($"sets {creators}.s_lazy", StringComparison.Ordinal));
        Assert.DoesNotContain(unseeded, u => u.Member == $"{creators}.Fixed");
        Assert.DoesNotContain(unseeded, u => u.Member.StartsWith(typeof(Statics).FullName + ".", StringComparison.Ordinal) && u.Reason.Contains("inside", StringComparison.Ordinal));
        Assert.All(unseeded, u => Assert.Same(typeof(Creators).Assembly, u.Assembly));
    }

    [Fact]
    public void TheCodeScan_DistinguishesLocalRandomCreationsFromFieldAssignments()
    {
        IReadOnlyList<RandomCode.RandomCreationSite> sites = RandomCode.FactsOf(typeof(Creators).Assembly).RandomCreations;
        string creators = typeof(Creators).FullName!;

        Assert.Contains(sites, site => site.Member == $"{creators}.NoSeed" && site.IsLocalValue && site.Clock == "no seed");
        Assert.Contains(sites, site => site.Member == $"{creators}.FromTicks" && site.IsLocalValue && site.Clock.Contains("Environment.TickCount", StringComparison.Ordinal));
        Assert.Contains(sites, site => site.Member == $"{creators}.FromGuid" && site.IsLocalValue && site.Clock.Contains("Guid.NewGuid", StringComparison.Ordinal));
        Assert.Contains(sites, site => site.Member == $"{creators}.Lazy" && !site.IsLocalValue);
        Assert.DoesNotContain(sites, site => site.Member == $"{creators}.Fixed");
    }

    [Fact]
    public void TheCodeScan_MapsThreadStaticRandomFieldsToEveryAccessMethod()
    {
        IReadOnlyList<RandomCode.ThreadStaticAccessSite> accesses = RandomCode.FactsOf(typeof(NatFloat).Assembly).ThreadStaticAccesses;

        Assert.Contains(accesses, access =>
            RandomCode.Member(access.Method) == "Vintagestory.API.MathTools.NatFloat.nextFloat" &&
            RandomCode.Member(access.Field) == "Vintagestory.API.MathTools.NatFloat.threadsafeRand");
    }

    [Fact]
    public void TheCodeScan_MapsUnreachableInstanceRandomFieldsToEveryAccessMethod()
    {
        IReadOnlyList<RandomCode.InstanceRandomAccessSite> accesses = RandomCode.FactsOf(typeof(UnreachableRandomFieldFixture).Assembly).InstanceRandomAccesses;
        string member = $"{typeof(UnreachableRandomFieldFixture).FullName}._random";
        string[] methods = [.. accesses.Where(access => RandomCode.Member(access.Field) == member)
            .Select(access => access.Method.Name).Distinct(StringComparer.Ordinal)];

        Assert.Contains(nameof(UnreachableRandomFieldFixture.Draw), methods);
        Assert.Contains(nameof(UnreachableRandomFieldFixture.Reset), methods);
    }

    [Fact]
    public void TheCodeScan_SkipsInstanceAccessHooksForReachedTypes()
    {
        IReadOnlyList<RandomCode.InstanceRandomAccessSite> accesses = RandomCode.FactsOf(typeof(ReachedBlockEntityRandomFixture).Assembly).InstanceRandomAccesses;
        string member = $"{typeof(ReachedBlockEntityRandomFixture).FullName}._random";

        Assert.DoesNotContain(accesses, access => RandomCode.Member(access.Field) == member);
    }

    private sealed class ReachedBlockEntityRandomFixture : BlockEntity
    {
        private readonly Random _random = new(1);

        public int Draw() => _random.Next();
    }

    [Fact]
    public void Hook_SeedsAnUnreachedInstanceRandomBeforeItsFirstDraw()
    {
        Assembly mod = typeof(UnseededRandomFieldFixture).Assembly;
        RandomSeeding.Hook([mod], [mod]);

        (int Draw, int OtherObjectDraw, int ConstructorDraw, IReadOnlyList<SeededRandom> Seeded) Replay()
        {
            SideSeeding seeding = new("server", 342, new SeedingLog());
            seeding.SetOwnerThread();
            RandomSeeding.Activate(EnumAppSide.Server, seeding);
            try
            {
                FieldInfo randomField = typeof(UnseededRandomFieldFixture).GetField("_random", BindingFlags.Instance | BindingFlags.NonPublic)!;
                UnseededRandomFieldFixture target = new();
                randomField.SetValue(target, new Random(1));
                int draw = target.Draw();

                UnseededRandomFieldFixture otherTarget = new();
                randomField.SetValue(otherTarget, new Random(1));
                int otherObjectDraw = UnseededRandomFieldFixture.DrawFrom(otherTarget);
                int constructorDraw = new UnseededRandomConstructorDrawFixture().FirstDraw;
                return (draw, otherObjectDraw, constructorDraw, seeding.Log.SeededList());
            }
            finally
            {
                RandomSeeding.Activate(EnumAppSide.Server, null);
            }
        }

        (int Draw, int OtherObjectDraw, int ConstructorDraw, IReadOnlyList<SeededRandom> Seeded) first = Replay();
        (int Draw, int OtherObjectDraw, int ConstructorDraw, IReadOnlyList<SeededRandom> Seeded) second = Replay();

        Assert.Equal(first.Draw, second.Draw);
        Assert.Equal(first.OtherObjectDraw, second.OtherObjectDraw);
        Assert.Equal(first.ConstructorDraw, second.ConstructorDraw);
        Assert.Contains(first.Seeded, seeded => seeded.Member == $"{typeof(UnseededRandomFieldFixture).FullName}._random");
        Assert.Contains(first.Seeded, seeded => seeded.Member == $"{typeof(UnseededRandomConstructorDrawFixture).FullName}._random");
    }

    [Fact]
    public void Hook_UsesTheClientSeedForClientRandomCreationWhenBothSidesAreActive()
    {
        Assembly mod = typeof(UnseededRandomFixture).Assembly;
        RandomSeeding.Hook([mod], [mod]);
        const int serverSeed = 41;
        const int clientSeed = 99;
        string clientMethod = RandomCode.Member(typeof(Vintagestory.Client.ClientRandomCreationFixture)
            .GetMethod(nameof(Vintagestory.Client.ClientRandomCreationFixture.Draw))!);
        string commonMethod = RandomCode.Member(typeof(Vintagestory.GameContent.CommonRandomCreationFixture)
            .GetMethod(nameof(Vintagestory.GameContent.CommonRandomCreationFixture.Draw))!);
        string staticCommonMethod = RandomCode.Member(typeof(Vintagestory.GameContent.StaticCommonRandomCreationFixture)
            .GetMethod(nameof(Vintagestory.GameContent.StaticCommonRandomCreationFixture.Draw))!);

        (int ActualClient, int ExpectedClient, int ActualCommon, int ExpectedCommon, int ActualStaticCommon, int ExpectedStaticCommon) Replay()
        {
            SideSeeding server = new("server", serverSeed, new SeedingLog());
            SideSeeding client = new("client", clientSeed, new SeedingLog());
            Vintagestory.GameContent.CommonRandomCreationFixture common = new();
            client.SeedObject(common, "client-common-rng");
            server.SetOwnerThread();
            RandomSeeding.Activate(EnumAppSide.Server, server);
            RandomSeeding.Activate(EnumAppSide.Client, client);
            try
            {
                _ = UnseededRandomFixture.Draw();
                int actualClient = 0;
                int expectedClient = 0;
                int actualCommon = 0;
                int expectedCommon = 0;
                int actualStaticCommon = 0;
                int expectedStaticCommon = 0;
                Exception? failure = null;
                Thread worker = new(() =>
                {
                    try
                    {
                        SideSeeding expectedStream = new("client", clientSeed, new SeedingLog());
                        string key = expectedStream.NextRandomStream(clientMethod);
                        expectedClient = new Random(RandomStreams.Mix(clientSeed, key)).Next();
                        key = expectedStream.NextRandomStream(commonMethod);
                        expectedCommon = new Random(RandomStreams.Mix(clientSeed, key)).Next();
                        actualClient = Vintagestory.Client.ClientRandomCreationFixture.Draw();
                        actualCommon = common.Draw();
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                })
                {
                    Name = "Pharos client deterministic worker",
                };
                worker.Start();
                worker.Join();

                Thread clientOwner = new(() =>
                {
                    try
                    {
                        client.SetOwnerThread();
                        Thread staticWorker = new(() =>
                        {
                            try
                            {
                                SideSeeding expectedStream = new("client", clientSeed, new SeedingLog());
                                string key = expectedStream.NextRandomStream(staticCommonMethod);
                                expectedStaticCommon = new Random(RandomStreams.Mix(clientSeed, key)).Next();
                                actualStaticCommon = Vintagestory.GameContent.StaticCommonRandomCreationFixture.Draw();
                            }
                            catch (Exception ex)
                            {
                                failure = ex;
                            }
                        })
                        {
                            Name = "Pharos shared client deterministic worker",
                        };
                        staticWorker.Start();
                        staticWorker.Join();
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                })
                {
                    Name = "Pharos client side owner",
                };
                clientOwner.Start();
                clientOwner.Join();
                if (failure != null) throw new InvalidOperationException("Client Random creation failed on its worker.", failure);
                return (actualClient, expectedClient, actualCommon, expectedCommon, actualStaticCommon, expectedStaticCommon);
            }
            finally
            {
                RandomSeeding.Activate(EnumAppSide.Client, null);
                RandomSeeding.Activate(EnumAppSide.Server, null);
            }
        }

        (int ActualClient, int ExpectedClient, int ActualCommon, int ExpectedCommon, int ActualStaticCommon, int ExpectedStaticCommon) first = Replay();
        (int ActualClient, int ExpectedClient, int ActualCommon, int ExpectedCommon, int ActualStaticCommon, int ExpectedStaticCommon) second = Replay();

        Assert.Equal(first.ExpectedClient, first.ActualClient);
        Assert.Equal(first.ExpectedCommon, first.ActualCommon);
        Assert.Equal(first.ExpectedStaticCommon, first.ActualStaticCommon);
        Assert.Equal(first.ActualClient, second.ActualClient);
        Assert.Equal(first.ActualCommon, second.ActualCommon);
        Assert.Equal(first.ActualStaticCommon, second.ActualStaticCommon);
    }

    [Fact]
    public void Hook_BoxesValueTypeContextWhenReplacingLocalRandomCreation()
    {
        Assembly mod = typeof(UnseededRandomFixture).Assembly;
        RandomSeeding.Hook([mod], [mod]);
        const int seed = 342;
        string member = RandomCode.Member(typeof(Vintagestory.GameContent.ValueTypeRandomCreationFixture)
            .GetMethod(nameof(Vintagestory.GameContent.ValueTypeRandomCreationFixture.Draw))!);

        (int Actual, int Expected) Replay()
        {
            SideSeeding active = new("server", seed, new SeedingLog());
            active.SetOwnerThread();
            RandomSeeding.Activate(EnumAppSide.Server, active);
            try
            {
                SideSeeding expectedStream = new("server", seed, new SeedingLog());
                string key = expectedStream.NextRandomStream(member);
                int expected = new Random(RandomStreams.Mix(seed, key)).Next();
                int actual = new Vintagestory.GameContent.ValueTypeRandomCreationFixture().Draw();
                return (actual, expected);
            }
            finally
            {
                RandomSeeding.Activate(EnumAppSide.Server, null);
            }
        }

        (int Actual, int Expected) first = Replay();
        (int Actual, int Expected) second = Replay();

        Assert.Equal(first.Expected, first.Actual);
        Assert.Equal(first.Actual, second.Actual);
    }

    [Fact]
    public void Hook_DoesNotPassUninitializedThisForRandomCreatedInAConstructor()
    {
        Assembly mod = typeof(UnseededRandomFixture).Assembly;
        RandomSeeding.Hook([mod], [mod]);
        const int seed = 342;
        string member = RandomCode.Member(typeof(LocalRandomConstructorFixture).GetConstructor(Type.EmptyTypes)!);

        (int Actual, int Expected) Replay()
        {
            SideSeeding active = new("server", seed, new SeedingLog());
            active.SetOwnerThread();
            RandomSeeding.Activate(EnumAppSide.Server, active);
            try
            {
                SideSeeding expectedStream = new("server", seed, new SeedingLog());
                string key = expectedStream.NextRandomStream(member);
                int expected = new Random(RandomStreams.Mix(seed, key)).Next();
                int actual = new LocalRandomConstructorFixture().FirstDraw;
                return (actual, expected);
            }
            finally
            {
                RandomSeeding.Activate(EnumAppSide.Server, null);
            }
        }

        (int Actual, int Expected) first = Replay();
        (int Actual, int Expected) second = Replay();

        Assert.Equal(first.Expected, first.Actual);
        Assert.Equal(first.Actual, second.Actual);
    }

    [Fact]
    public void Hook_ReportsSharedRandomCreationWhenWorkerHasNoSideContext()
    {
        Assembly mod = typeof(UnseededRandomFixture).Assembly;
        RandomSeeding.Hook([mod], [mod]);
        SideSeeding server = new("server", 41, new SeedingLog());
        SideSeeding client = new("client", 99, new SeedingLog());
        server.SetOwnerThread();
        RandomSeeding.Activate(EnumAppSide.Server, server);
        RandomSeeding.Activate(EnumAppSide.Client, client);
        string member = RandomCode.Member(typeof(Vintagestory.GameContent.StaticCommonRandomCreationFixture)
            .GetMethod(nameof(Vintagestory.GameContent.StaticCommonRandomCreationFixture.Draw))!);

        try
        {
            Thread worker = new(() => _ = Vintagestory.GameContent.StaticCommonRandomCreationFixture.Draw())
            {
                Name = "Pharos side-less shared worker",
            };
            using (ExecutionContext.SuppressFlow()) worker.Start();
            worker.Join();
        }
        finally
        {
            RandomSeeding.Activate(EnumAppSide.Client, null);
            RandomSeeding.Activate(EnumAppSide.Server, null);
        }

        Assert.Contains(RandomSeeding.PatchFailures, failure =>
            failure.Assembly == mod &&
            failure.Member == member &&
            failure.Reason == "a local Random was created without a server or client side context");
    }

    [Fact]
    public void TheCodeScan_DoesNotReportRandomCreatedByAStaticInitializerLambda()
    {
        _ = RandomCode.StaticFields(typeof(StaticInitializerRandom).Assembly);
        IReadOnlyList<UnseededRandom> unseeded = RandomCode.FactsOf(typeof(StaticInitializerRandom).Assembly).Unseeded;

        Assert.DoesNotContain(unseeded, item => item.Member == $"{typeof(StaticInitializerRandom).FullName}..cctor");
    }

    [Fact]
    public void TheCodeScan_ReportsRandomCreatedByAStaticInitializerLambdaThatEscapes()
    {
        _ = RandomCode.StaticFields(typeof(EscapingStaticInitializerRandom).Assembly);
        IReadOnlyList<UnseededRandom> unseeded = RandomCode.FactsOf(typeof(EscapingStaticInitializerRandom).Assembly).Unseeded;

        Assert.Contains(unseeded, item => item.Member == $"{typeof(EscapingStaticInitializerRandom).FullName}..cctor");
    }

    [Fact]
    public void TheCodeScan_ReportsRandomCreatedByAStaticInitializerLambdaStoredInAHolder()
    {
        _ = RandomCode.StaticFields(typeof(HeldStaticInitializerRandom).Assembly);
        IReadOnlyList<UnseededRandom> unseeded = RandomCode.FactsOf(typeof(HeldStaticInitializerRandom).Assembly).Unseeded;

        Assert.Contains(unseeded, item => item.Member == $"{typeof(HeldStaticInitializerRandom).FullName}..cctor");
    }

    [Fact]
    public void TheCodeScan_ReportsRandomCreatedByAStaticInitializerLambdaRetainedAfterImmediateUse()
    {
        _ = RandomCode.StaticFields(typeof(RetainedStaticInitializerRandom).Assembly);
        IReadOnlyList<UnseededRandom> unseeded = RandomCode.FactsOf(typeof(RetainedStaticInitializerRandom).Assembly).Unseeded;

        Assert.Contains(unseeded, item => item.Member == $"{typeof(RetainedStaticInitializerRandom).FullName}..cctor");
    }

    [Fact]
    public void TheCodeScan_ReportsRandomCreatedByAStaticConstructorWithoutASeedableField()
    {
        IReadOnlyList<UnseededRandom> unseeded = RandomCode.FactsOf(typeof(StaticConstructorWithoutRandomField).Assembly).Unseeded;

        Assert.Contains(unseeded, item => item.Member == $"{typeof(StaticConstructorWithoutRandomField).FullName}..cctor");
    }

    [Fact]
    public void TheCodeScan_ReportsRandomDrawnByAStaticConstructorEvenWhenItHasASeedableField()
    {
        IReadOnlyList<UnseededRandom> unseeded = RandomCode.FactsOf(typeof(StaticConstructorWithRandomField).Assembly).Unseeded;

        Assert.Contains(unseeded, item => item.Member == $"{typeof(StaticConstructorWithRandomField).FullName}..cctor");
    }

    [Fact]
    public void TheCodeScan_ReportsEscapingLambdaBeforeASeparateSeededFactoryInTheSameInitializer()
    {
        IReadOnlyList<UnseededRandom> unseeded = RandomCode.FactsOf(typeof(EscapingBeforeSeededFactory).Assembly).Unseeded;

        Assert.Contains(unseeded, item => item.Member == $"{typeof(EscapingBeforeSeededFactory).FullName}..cctor");
    }

    [Fact]
    public void TheCodeScan_ReportsTransientRandomDrawInsideASeededStaticInitializerLambda()
    {
        IReadOnlyList<UnseededRandom> unseeded = RandomCode.FactsOf(typeof(TransientRandomInStaticFactory).Assembly).Unseeded;

        Assert.Contains(unseeded, item => item.Member == $"{typeof(TransientRandomInStaticFactory).FullName}..cctor");
    }

    [Fact]
    public void UnseededModSources_AreListedAndWrittenAsWarnings()
    {
        IsolationLog.Notes? previous = RandomSeeding.Notes;
        IsolationLog.Notes notes = new();
        RandomSeeding.Notes = notes;
        try
        {
            Assembly mod = typeof(PharosHookModSystem).Assembly;
            GameRandom random = new(new TestRandomSide(mod));
            string member = $"{typeof(UnseededRandomFixture).FullName}.{nameof(UnseededRandomFixture.Draw)}";
            Assert.Contains(random.Unseeded, source => source.Assembly == mod && source.Member == member);

            string warning = $"Warning: mod 'PharosHookMod' has unseeded random source {member}";
            Assert.Contains(warning, notes.Text);
            _ = random.Unseeded;
            Assert.Equal(1, notes.Text.Split(warning, StringSplitOptions.None).Length - 1);
        }
        finally
        {
            RandomSeeding.Notes = previous;
        }
    }

    [Fact]
    public void UnseededSourcesWithTheSameMemberAndReason_AreKeptForEachAssembly()
    {
        const string member = "Example.ModRandomFactory.Create";
        const string reason = "creates a new Random with no seed inside the method";
        UnseededRandom[] sources = GameRandom.DistinctUnseeded(
        [
            new(member, reason, typeof(PharosHookModSystem).Assembly),
            new(member, reason, typeof(SeededRandomUnitTests).Assembly),
        ]);

        Assert.Equal(2, sources.Length);
        Assert.Equal(2, sources.Select(source => source.Assembly).Distinct().Count());
    }

    [Fact]
    public void ABlockEntityInitializedTwice_IsSeededOnce()
    {
        SampleBlockEntity blockEntity = new() { Pos = new BlockPos(1, 2, 3) };
        SideSeeding seeding = new("server", 5, new SeedingLog());
        seeding.SeedBlockEntity(blockEntity);
        Random expected = new(RandomStreams.Mix(5, $"server:be:@1,2,3#0:{typeof(SampleBlockEntity).FullName}.Rand"));
        Assert.Equal(Draw(expected), Draw(blockEntity.Rand));

        // As BELargeGear3m.CountGears does: the stream goes on rather than starting over.
        seeding.SeedBlockEntity(blockEntity);
        Assert.Equal(Draw(expected), Draw(blockEntity.Rand));
        Assert.Equal(1, Assert.Single(seeding.Log.SeededList()).Count);
    }

    [Fact]
    public void TheInitializersPharosPatches_AreTheGamesCallers()
    {
        IReadOnlyList<MethodBase> initializers = RandomCode.FactsOf(typeof(Vintagestory.Server.ServerMain).Assembly).Initializers;
        Assert.Contains(initializers, m => RandomCode.Member(m) == "Vintagestory.Server.ServerWorldMap.SpawnBlockEntity");
        Assert.Contains(initializers, m => RandomCode.Member(m) == "Vintagestory.Server.ServerMain.SpawnEntity_internal");
        Assert.Contains(initializers, m => RandomCode.Member(m) == "Vintagestory.Client.NoObf.ClientSystemEntities.entityFromPacket");
    }

    [Fact]
    public async Task ASeededScenario_SaysItsSeedFirst()
    {
        ScenarioRunnerHarness.RunResult seeded = await ScenarioRunnerHarness.RunAsync(typeof(PipelineSample), nameof(PipelineSample.Seeded));
        string output = Assert.Single(seeded.Passed).Output;
        string[] lines = output.Split(Environment.NewLine);
        Assert.StartsWith("Vintage Story ", lines[0]);
        Assert.Equal("Random seed: 1234 ([Seeded] on the method). Replay it with PHAROS_RANDOM_SEED=1234.", lines[1]);
        Assert.Equal(1234, PipelineSample.SeenSeed);

        ScenarioRunnerHarness.RunResult plain = await ScenarioRunnerHarness.RunAsync(typeof(PipelineSample), nameof(PipelineSample.Plain));
        Assert.DoesNotContain("Random seed", Assert.Single(plain.Passed).Output);
        Assert.Null(PipelineSample.SeenSeed);
    }

    private static int[] Draw(Random random) => [.. Enumerable.Range(0, 8).Select(_ => random.Next())];

    private static class Statics
    {
        public static Random Plain = new(5);
        public static readonly Random ReadOnly = new();
        public static ThreadSafeRandom Locked = new();
        public static NormalRandom Normal = new();
        public static Random Twice = new(9);
        public static ThreadLocal<Random> PerThread = new(() => new Random());

        [ThreadStatic]
        public static Random? ThisThread;
    }

    private sealed class UnreachableRandomFieldFixture
    {
        private Random _random = new();

        public int Draw() => _random.Next();

        public void Reset() => _random = new Random(1);
    }

    private static class GenericHolder<T>
    {
        public static Random Rand = new();
    }

    private static class StaticInitializerRandom
    {
        public static Random Value = Create(static () => new Random());

        private static Random Create(Func<Random> factory) => factory();
    }

    private static class EscapingStaticInitializerRandom
    {
        public static Random Value = new(1);
        public static Func<Random> Factory = static () => new Random();
    }

    private static class HeldStaticInitializerRandom
    {
        public static Random Value = new(1);
        public static RandomFactoryHolder Holder = new(static () => new Random());
    }

    private static class RetainedStaticInitializerRandom
    {
        private static Func<Random> s_factory = static () => new Random();
        public static Random Value = Create(s_factory);
        public static Func<Random> Later = s_factory;

        private static Random Create(Func<Random> factory) => factory();
    }

    private static class StaticConstructorWithoutRandomField
    {
        public static int Value;

        static StaticConstructorWithoutRandomField() => Value = new Random().Next();
    }

    private static class StaticConstructorWithRandomField
    {
        public static Random Seedable = new(1);
        public static int Value;

        static StaticConstructorWithRandomField() => Value = new Random().Next();
    }

    private static class EscapingBeforeSeededFactory
    {
        private static Func<Random>? s_later;
        public static Random Value;

        static EscapingBeforeSeededFactory()
        {
            StoreForLater(static () => new Random());
            Value = Create(static () => new Random());
        }

        private static void StoreForLater(Func<Random> factory) => s_later = factory;

        private static Random Create(Func<Random> factory) => factory();
    }

    private static class TransientRandomInStaticFactory
    {
        public static int Noise;
        public static Random Value = Create(static () =>
        {
            Noise = new Random().Next();
            return new Random();
        });

        private static Random Create(Func<Random> factory) => factory();
    }

    private sealed class RandomFactoryHolder(Func<Random> factory)
    {
        public Func<Random> Factory { get; } = factory;
    }

    private sealed class TestRandomSide(Assembly mod) : RandomSide
    {
        public override string Label => "Host";
        public override string Key => "server";
        public override EnumAppSide AppSide => EnumAppSide.Server;
        public override bool HasOwnThread => false;
        public override void Run(Action action) => action();
        public override IEnumerable<Assembly> ModAssemblies() => [mod];
        public override IEnumerable<Assembly> VanillaModAssemblies() => [];
        public override void SeedObjects(SideSeeding seeding) { }
    }

    private sealed class OwnRandom : Random
    {
        private int _state;

        public override int Next() => _state++;
    }

#pragma warning disable CA1822, IDE0051
    private sealed class Creators
    {
        private Random? held = new Random();

        public int NoSeed() => new Random().Next();

        public int FromTicks() => new Random(Environment.TickCount).Next();

        public int FromGuid() => new Random(Guid.NewGuid().GetHashCode()).Next();

        public int Fixed() => new Random(12).Next();

        public Func<int> InALambda() => () => new Random().Next();

        private static Random? s_lazy;

        public Random? Held => held;

        public Random Lazy() => s_lazy ??= new Random();
    }

    private sealed class SampleBlockEntity : Vintagestory.API.Common.BlockEntity
    {
        public Random Rand = new(1);
    }
#pragma warning restore CA1822, IDE0051

    private sealed class Samples
    {
        [Seeded(1234)]
        public void FixedSeed()
        {
        }

        [Seeded]
        public void Hashed()
        {
        }

        public void Plain()
        {
        }

        public void Row(double a, string b, object? c)
        {
        }
    }

    [Seeded(77)]
    private sealed class SeededClass
    {
        public void Plain()
        {
        }
    }

#pragma warning disable xUnit1000 // Samples are private so the real test run does not discover them.
    private sealed class PipelineSample : IAsyncLifetime, IScenarioLifecycle
    {
        public static int? SeenSeed;

        public Task InitializeAsync() => Task.CompletedTask;

        public Task DisposeAsync() => Task.CompletedTask;

        void IScenarioLifecycle.BeforeBody() => SeenSeed = ScenarioTestInfo.Current?.RandomSeed?.Seed;

        Task IScenarioLifecycle.ApplyEnvironmentsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        Task IScenarioLifecycle.CleanupEnvironmentsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        void IScenarioLifecycle.CheckLoggedErrors()
        {
        }

        void IScenarioLifecycle.BodyTimedOut(bool stillRunning)
        {
        }

        string? IScenarioLifecycle.CaptureFailure(ScenarioTestInfo test, Exception exception, bool timedOut) => null;

        Zaldaryon.Pharos.Server.EmbeddedServerHost? IScenarioLifecycle.FixtureServer => null;

        [ServerScenario, Seeded(1234)]
        public void Seeded()
        {
        }

        [ServerScenario]
        public void Plain()
        {
        }
    }
#pragma warning restore xUnit1000
}

/// <summary>The tests that seed process-wide static generators run one at a time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SeededRandomCollection
{
    public const string Name = "Seeded random";
}
