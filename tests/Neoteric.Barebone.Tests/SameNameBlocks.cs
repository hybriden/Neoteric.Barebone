using EPiServer.Core;
using EPiServer.DataAnnotations;

namespace Neoteric.Barebone.Tests.First
{
    [ContentType]
    public class SameNameBlock : BlockData;
}

namespace Neoteric.Barebone.Tests.Second
{
    [ContentType]
    public class SameNameBlock : BlockData;
}
