using Xunit;

public class GreeterTests
{
    [Fact]
    public void Greets_by_name() =>
        Assert.Equal("Hello, Syed", Greeter.Greet("Syed"));

    [Fact]
    public void Trims_whitespace() =>
        Assert.Equal("Hello, Syed", Greeter.Greet("  Syed  "));

    [Fact]
    public void Handles_blank_name() =>
        Assert.Equal("Hello, stranger", Greeter.Greet("   "));
}
