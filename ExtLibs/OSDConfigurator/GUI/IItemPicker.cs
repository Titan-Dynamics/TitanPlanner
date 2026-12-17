using OSDConfigurator.Models;

namespace OSDConfigurator.GUI
{
    /// <summary>What has one of a screen's items picked: the one the preview (<see cref="LayoutControl"/>) marks, and picks as it is pressed.</summary>
    public interface IItemPicker
    {
        OSDItem SelectedItem { get; set; }
    }
}
