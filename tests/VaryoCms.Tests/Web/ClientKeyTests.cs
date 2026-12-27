using System.Net;
using VaryoCms.Web.Support;

namespace VaryoCms.Tests.Web;

public class ClientKeyTests
{
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    public void Address_is_reduced_to_the_client_network(string address, string expected)
        => Assert.Equal(expected, ClientKey.From(IPAddress.Parse(address)));

    [Fact]
    public void Missing_address_has_its_own_partition() => Assert.Equal("unknown", ClientKey.From(null));
}
