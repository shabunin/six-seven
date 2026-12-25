using System.Windows;
using System.Windows.Markup;

/// <summary>A ribbon with about everything that fits into one.</summary>
static class RibbonScene
{
    // Markup that is read while the program runs only knows the assemblies that are loaded already.
    public static FrameworkElement Make() => typeof(System.Windows.Controls.Ribbon.Ribbon).Assembly == null ? null! : (FrameworkElement)XamlReader.Parse("""
        <DockPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Name="InWindow" Width="900" Height="260" Background="White">
          <DockPanel.Resources>
            <DrawingImage x:Key="Round"><DrawingImage.Drawing><GeometryDrawing Brush="SteelBlue"><GeometryDrawing.Geometry><EllipseGeometry Center="16,16" RadiusX="16" RadiusY="16"/></GeometryDrawing.Geometry></GeometryDrawing></DrawingImage.Drawing></DrawingImage>
            <DrawingImage x:Key="Square"><DrawingImage.Drawing><GeometryDrawing Brush="Tomato"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,0,32,32"/></GeometryDrawing.Geometry></GeometryDrawing></DrawingImage.Drawing></DrawingImage>
          </DockPanel.Resources>
          <Ribbon DockPanel.Dock="Top" x:Name="TheRibbon" Title="A title">
            <Ribbon.HelpPaneContent><RibbonButton SmallImageSource="{StaticResource Round}" ToolTip="Help"/></Ribbon.HelpPaneContent>
            <Ribbon.QuickAccessToolBar>
              <RibbonQuickAccessToolBar>
                <RibbonButton SmallImageSource="{StaticResource Round}"/>
                <RibbonButton SmallImageSource="{StaticResource Square}"/>
              </RibbonQuickAccessToolBar>
            </Ribbon.QuickAccessToolBar>
            <Ribbon.ApplicationMenu>
              <RibbonApplicationMenu SmallImageSource="{StaticResource Round}" x:Name="TheMenu">
                <RibbonApplicationMenuItem Header="Open" ImageSource="{StaticResource Round}"/>
                <RibbonSeparator/>
                <RibbonApplicationSplitMenuItem Header="Save" ImageSource="{StaticResource Square}"><RibbonApplicationMenuItem Header="Save as"/></RibbonApplicationSplitMenuItem>
              </RibbonApplicationMenu>
            </Ribbon.ApplicationMenu>
            <Ribbon.ContextualTabGroups><RibbonContextualTabGroup Header="Tables" Background="Orange" Visibility="Visible"/></Ribbon.ContextualTabGroups>
            <RibbonTab Header="Start" KeyTip="S" x:Name="Start">
              <RibbonGroup Header="Clipboard" SmallImageSource="{StaticResource Round}">
                <RibbonSplitButton x:Name="Paste" Label="Paste" LargeImageSource="{StaticResource Square}" KeyTip="V"><RibbonMenuItem Header="As text"/><RibbonMenuItem Header="As picture"/></RibbonSplitButton>
                <RibbonButton x:Name="Cut" Label="Cut" SmallImageSource="{StaticResource Round}"/>
                <RibbonButton Label="Copy" SmallImageSource="{StaticResource Square}"/>
                <RibbonButton Label="Off" SmallImageSource="{StaticResource Round}" IsEnabled="False"/>
              </RibbonGroup>
              <RibbonGroup Header="Choice">
                <RibbonCheckBox Label="Check" IsChecked="True"/>
                <RibbonRadioButton Label="One" IsChecked="True" SmallImageSource="{StaticResource Round}"/>
                <RibbonToggleButton Label="Pressed" IsChecked="True" SmallImageSource="{StaticResource Square}"/>
                <RibbonSeparator/>
                <RibbonTextBox x:Name="Field" Label="Text" Text="some text"/>
                <RibbonComboBox x:Name="Combo" Label="Font" SelectionBoxWidth="80">
                  <RibbonGallery x:Name="Fonts" SelectedValue="Second" SelectedValuePath="Content" MaxColumnCount="1"><RibbonGalleryCategory><RibbonGalleryItem Content="First"/><RibbonGalleryItem Content="Second"/><RibbonGalleryItem Content="Third"/></RibbonGalleryCategory></RibbonGallery>
                </RibbonComboBox>
                <RibbonMenuButton x:Name="More" Label="Menu" SmallImageSource="{StaticResource Round}"><RibbonMenuItem Header="First" IsCheckable="True" IsChecked="True"/><RibbonSplitMenuItem Header="Second"><RibbonMenuItem Header="Deep"/></RibbonSplitMenuItem></RibbonMenuButton>
              </RibbonGroup>
              <RibbonGroup Header="Gallery">
                <RibbonMenuButton x:Name="Colours" Label="Colours" LargeImageSource="{StaticResource Round}"><RibbonGallery MaxColumnCount="3"><RibbonGalleryCategory Header="Colours"><RibbonGalleryItem><Rectangle Width="20" Height="20" Fill="Red"/></RibbonGalleryItem><RibbonGalleryItem IsSelected="True"><Rectangle Width="20" Height="20" Fill="Green"/></RibbonGalleryItem><RibbonGalleryItem><Rectangle Width="20" Height="20" Fill="Blue"/></RibbonGalleryItem></RibbonGalleryCategory></RibbonGallery></RibbonMenuButton>
              </RibbonGroup>
            </RibbonTab>
            <RibbonTab Header="View" x:Name="ViewTab"><RibbonGroup Header="Zoom"><RibbonButton Label="Larger" LargeImageSource="{StaticResource Round}"/></RibbonGroup></RibbonTab>
            <RibbonTab Header="Cells" ContextualTabGroupHeader="Tables"><RibbonGroup Header="Cell"><RibbonButton Label="Join" LargeImageSource="{StaticResource Square}"/></RibbonGroup></RibbonTab>
          </Ribbon>
          <TextBox Text="Below the ribbon"/>
        </DockPanel>
        """);
}
