#if (framework == "xunit3")
using Zaldaryon.Pharos.XUnit.V3;
#elif (framework == "nunit")
using Zaldaryon.Pharos.NUnit;
#elif (framework == "mstest")
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zaldaryon.Pharos.MSTest;
#elif (framework == "tunit")
using Zaldaryon.Pharos.TUnit;
#else
using Zaldaryon.Pharos.XUnit;
#endif

namespace PharosModTests;

/// <summary>
/// Boots a server and an engine-mode client with the mod, joins, walks and looks around, and fails
/// on a crash, a disconnect, a timeout or an error logged on either side. See docs/smoke-test.md.
/// </summary>
#if (framework == "mstest")
[TestClass]
#elif (framework == "tunit")
[InheritsTests]
#endif
public sealed class Smoke : ModSmokeTest;
