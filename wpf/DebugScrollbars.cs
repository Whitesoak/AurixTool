using System.Windows;
using System.Windows.Markup;

namespace AurixDesktop
{
    internal sealed partial class WpfDebugWindow
    {
        // Scoped to Debug. Keep WPF's native drag, scroll and page behavior.
        static Style Scrollbars()
        {
            return (Style)XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
    <Setter Property='Width' Value='12'/>
    <Setter Property='Template'>
        <Setter.Value>
            <ControlTemplate TargetType='ScrollBar'>
                <Border Background='#1B1C1E'>
                    <Track x:Name='PART_Track' IsDirectionReversed='True' Orientation='{TemplateBinding Orientation}'>
                        <Track.DecreaseRepeatButton>
                            <RepeatButton x:Name='before' Command='ScrollBar.PageUpCommand' Focusable='False' Opacity='0'/>
                        </Track.DecreaseRepeatButton>
                        <Track.Thumb>
                            <Thumb x:Name='grip' Background='#51565F'>
                                <Thumb.Template>
                                    <ControlTemplate TargetType='Thumb'>
                                        <Border Background='{TemplateBinding Background}' Margin='2' CornerRadius='3'/>
                                    </ControlTemplate>
                                </Thumb.Template>
                            </Thumb>
                        </Track.Thumb>
                        <Track.IncreaseRepeatButton>
                            <RepeatButton x:Name='after' Command='ScrollBar.PageDownCommand' Focusable='False' Opacity='0'/>
                        </Track.IncreaseRepeatButton>
                    </Track>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property='Orientation' Value='Horizontal'>
                        <Setter TargetName='PART_Track' Property='IsDirectionReversed' Value='False'/>
                        <Setter TargetName='before' Property='Command' Value='ScrollBar.PageLeftCommand'/>
                        <Setter TargetName='after' Property='Command' Value='ScrollBar.PageRightCommand'/>
                    </Trigger>
                    <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='grip' Property='Background' Value='#7D8A9B'/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
    <Style.Triggers>
        <Trigger Property='Orientation' Value='Horizontal'>
            <Setter Property='Width' Value='Auto'/>
            <Setter Property='Height' Value='12'/>
        </Trigger>
    </Style.Triggers>
</Style>");
        }
    }
}
