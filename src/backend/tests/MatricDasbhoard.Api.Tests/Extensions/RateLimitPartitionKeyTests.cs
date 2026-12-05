using System.Net;
using MatricDasbhoard.WebApi.Extensions;

namespace MatricDasbhoard.Api.Tests.Extensions;

public class RateLimitPartitionKeyTests
{
    [Theory]
    [InlineData("2001:db8:1234:5678:aaaa:bbbb:cccc:dddd", "2001:db8:1234:5678::/64")]
    [InlineData("2001:db8:1234:5678::1", "2001:db8:1234:5678::/64")]
    [InlineData("2001:db8:1234:5679::1", "2001:db8:1234:5679::/64")]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("::1", "::/64")]
    public void ClientAddressKey_GroupsIpv6ByPrefixAndKeepsIpv4(string address, string expected)
    {
        Assert.Equal(expected, RateLimiterExtensions.ClientAddressKey(IPAddress.Parse(address)));
    }

    [Fact]
    public void ClientAddressKey_AddressesInTheSameSlash64_ShareOneBucket()
    {
        var first = RateLimiterExtensions.ClientAddressKey(IPAddress.Parse("2001:db8:0:1:1111:2222:3333:4444"));
        var second = RateLimiterExtensions.ClientAddressKey(IPAddress.Parse("2001:db8:0:1:ffff:eeee:dddd:cccc"));
        var otherSubnet = RateLimiterExtensions.ClientAddressKey(IPAddress.Parse("2001:db8:0:2:1111:2222:3333:4444"));

        Assert.Equal(first, second);
        Assert.NotEqual(first, otherSubnet);
    }

    [Fact]
    public void ClientAddressKey_Unknown_ReturnsNull()
    {
        Assert.Null(RateLimiterExtensions.ClientAddressKey(null));
    }
}
