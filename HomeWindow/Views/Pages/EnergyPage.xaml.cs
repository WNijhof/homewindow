using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using HomeWindow.Core;

namespace HomeWindow.Views.Pages;

public partial class EnergyPage : UserControl
{
    public EnergyPage() => InitializeComponent();

    bool loadingMeters;

    public sealed record MeterOption(string Id, string Name);

    // The grid meters, and last "none": then the devices are added up, a plug marked as a meter among them
    void Meter_Loaded(object sender, RoutedEventArgs e)
    {
        loadingMeters = true;
        var options = HomeyStore.I.GridMeters().Select(d => new MeterOption(d.Id, d.Name))
            .Append(new MeterOption(HomeyConfig.NoGridMeter, Loc.T("Geen: tel de apparaten op")))
            .ToList();
        MeterChoice.ItemsSource = options;
        MeterChoice.SelectedItem = options.FirstOrDefault(o => o.Id == HomeyStore.I.Config?.GridMeterId) ?? options.FirstOrDefault();
        loadingMeters = false;
    }

    void Meter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loadingMeters || MeterChoice.SelectedItem is not MeterOption o) return;
        HomeyStore.I.ChooseGridMeter(o.Id);
    }

    void Solar_Loaded(object sender, RoutedEventArgs e)
    {
        SolarChoice.Children.Clear();
        foreach (var d in HomeyStore.I.SolarPanels())
        {
            var chip = new ToggleButton { Content = d.Name, Tag = d.Id, IsChecked = HomeyStore.I.Config?.ExcludedSolar.Contains(d.Id) != true };
            chip.SetResourceReference(StyleProperty, "ToggleChip");
            chip.Click += (_, _) => HomeyStore.I.CountSolar(d.Id, chip.IsChecked == true);
            SolarChoice.Children.Add(chip);
        }
    }

    void Battery_Loaded(object sender, RoutedEventArgs e)
    {
        BatteryChoice.Children.Clear();
        foreach (var d in HomeyStore.I.HomeBatteries())
        {
            var chip = new ToggleButton { Content = d.Name, Tag = d.Id, IsChecked = HomeyStore.I.Config?.ExcludedBatteries.Contains(d.Id) != true };
            chip.SetResourceReference(StyleProperty, "ToggleChip");
            chip.Click += (_, _) => HomeyStore.I.CountBattery(d.Id, chip.IsChecked == true);
            BatteryChoice.Children.Add(chip);
        }
    }

    void Reload_Click(object sender, RoutedEventArgs e)
    {
        HomeyStore.I.EnergyReportRequested = true;
        HomeyStore.I.Kick();
    }
}
