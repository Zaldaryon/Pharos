using Zaldaryon.Pharos.Visual;

namespace Zaldaryon.Pharos.Tests.Visual;

public sealed class CameraPathDriverTests
{
    [Fact]
    public void ParsesVanillaSaveTextIntoWorldUnitsAndRadians()
    {
        CameraPathDocument document = CameraPathDriver.ParseDocument("1,100,200,300,10,20,30,400,500,600,40,50,60,");

        Assert.Equal(1, document.Version);
        Assert.Collection(document.Points,
            point => Assert.Equal(new CameraPathPoint(1, 2, 3, 0.01f, 0.02f, 0.03f), point),
            point => Assert.Equal(new CameraPathPoint(4, 5, 6, 0.04f, 0.05f, 0.06f), point));
    }

    [Fact]
    public void ParsesVersionedJsonPath()
    {
        const string json = """
            {"version":1,"points":[
              {"x":1.25,"y":64,"z":-3,"pitch":0.5,"yaw":1,"roll":0},
              {"x":2.25,"y":64,"z":-3,"pitch":0.5,"yaw":1.5,"roll":0}
            ]}
            """;

        CameraPathDocument document = CameraPathDriver.ParseDocument(json);

        Assert.Equal(2, document.Points.Count);
        Assert.Equal(new CameraPathPoint(1.25, 64, -3, 0.5f, 1f, 0f), document.Points[0]);
        Assert.Equal(new CameraPathPoint(2.25, 64, -3, 0.5f, 1.5f, 0f), document.Points[1]);
    }

    [Theory]
    [InlineData("0,100,200,300,10,20,30,400,500,600,40,50,60")]
    [InlineData("1,100,,300,10,20,30,400,500,600,40,50,60")]
    [InlineData("1,100,200,300,10,20,30")]
    [InlineData("{\"version\":2,\"points\":[]}")]
    [InlineData("{\"version\":1,\"points\":[{\"x\":0,\"y\":0,\"z\":0,\"pitch\":0,\"yaw\":0,\"roll\":0}]}")]
    public void RejectsUnsupportedOrIncompletePaths(string text) =>
        Assert.Throws<InvalidDataException>(() => ParseAndValidate(text));

    [Fact]
    public void RejectsNonFinitePoints()
    {
        CameraPathDocument document = new(1,
        [
            new CameraPathPoint(0, 0, 0, 0, 0, 0),
            new CameraPathPoint(double.NaN, 0, 0, 0, 0, 0),
        ]);

        Assert.Throws<InvalidDataException>(() => CameraPathDriver.Validate(document));
    }

    private static void ParseAndValidate(string text) => CameraPathDriver.Validate(CameraPathDriver.ParseDocument(text));
}
