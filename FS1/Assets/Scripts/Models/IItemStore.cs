using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;

namespace FS1.Models
{
    public interface IItemStore
    {
        IReadOnlyList<Item> Items { get; }
        IReadOnlyList<ItemNo> DpTransformedItems { get; }
        bool HasEnoughMaterials(CmsFacilityRow facility);
        void Clear();
    }
}
