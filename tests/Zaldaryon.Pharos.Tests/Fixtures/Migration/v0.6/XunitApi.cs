using System.Threading.Tasks;

namespace Xunit
{
    public interface IAsyncLifetime
    {
        Task InitializeAsync();
        Task DisposeAsync();
    }
}

namespace Xunit.Abstractions
{
    public interface ITestOutputHelper
    {
    }
}
