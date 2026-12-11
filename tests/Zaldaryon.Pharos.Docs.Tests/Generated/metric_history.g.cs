// Generated from docs/metric-history.md
#nullable enable
#pragma warning disable CS0105, CS0168, CS0219, CS8600, CS8602, CS8604, CS8618, CS8669, CS0414, CS1998, CS0067, CS0649, CS0169, CS0618, CS4014, xUnit2029, xUnit1008

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;
using Vintagestory.Server;
using Xunit;
using ProtoBuf;
using Zaldaryon.Pharos;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Bridge;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Events;
using Zaldaryon.Pharos.Fixtures;
using Zaldaryon.Pharos.Graphics;
using Zaldaryon.Pharos.Network;
using Zaldaryon.Pharos.Player;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Translations;
using Zaldaryon.Pharos.UI;
using Zaldaryon.Pharos.Visual;
using Zaldaryon.Pharos.World;
using Zaldaryon.Pharos.Inspection;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.Audio;
using Zaldaryon.Pharos.Culling;
using Zaldaryon.Pharos.Input;
using Zaldaryon.Pharos.Memory;
using Zaldaryon.Pharos.Performance;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Docs.Tests;
using WorldOptions = global::Atlas.Api.WorldOptions;



namespace Zaldaryon.Pharos.Docs.Generated.metric_history.Snippet_1
{
using Zaldaryon.Pharos.Metrics;
#line 27 "docs/metric-history.md"
[CollectMetrics(Version = 2)]
public class ForgeTests : ClientServerScenarioBase { }
#line default
}


namespace Zaldaryon.Pharos.Docs.Generated.metric_history.Snippet_2
{
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Metrics.History;
#line 38 "docs/metric-history.md"
[CollectMetrics]
public class ForgeBudgetTests : ClientServerScenarioBase
{
    public void CheckForge(double[] samples)
    {
        foreach (double ms in samples) Zaldaryon.Pharos.Metrics.Metrics.Record("forge.ms", ms, MetricUnit.Milliseconds);

        PerfBudget.AssertNoRegression("forge.ms", samples,
            History.Last(20, testbed: "linux-llvmpipe"));
    }
}
#line default
}
