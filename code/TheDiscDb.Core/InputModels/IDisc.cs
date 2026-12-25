using TheDiscDb.InputModels;

namespace TheDiscDb.InputModels
{
    using System.Collections.Generic;
    using System.ComponentModel.DataAnnotations.Schema;

    public interface IDisc
    {
        int Index { get; }
        string? Slug { get; }
        string? Name { get; }
        string? Format { get; }
    }
}
