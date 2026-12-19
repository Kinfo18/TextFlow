using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TextBox = System.Windows.Controls.TextBox;

namespace TextFlow.Spikes;

/// <summary>The window the stress run dictates into: two text boxes, told what to do through standard input.</summary>
internal static class StressWindow
{
    public const string Command = "voice-stress-window";

    public static int Run()
    {
        var thread = new Thread(Show);
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return 0;
    }

    private static void Show()
    {
        TextBox[] boxes = [Box(), Box()];
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock
        {
            Text = "Prueba de estrés del dictado. No toques el teclado ni el ratón; para pararla, cambia de ventana.",
            Margin = new Thickness(0, 0, 0, 8),
        });
        panel.Children.Add(boxes[0]);
        panel.Children.Add(boxes[1]);
        var window = new Window { Title = "TextFlow: prueba de estrés", Width = 720, Height = 560, Content = panel };
        window.ContentRendered += (_, _) =>
        {
            window.Activate();
            Keyboard.Focus(boxes[0]);
            new Thread(() => Serve(window, boxes)) { IsBackground = true }.Start();
        };
        new System.Windows.Application().Run(window);
    }

    private static TextBox Box() => new()
    {
        Height = 210,
        Margin = new Thickness(0, 0, 0, 8),
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        IsUndoEnabled = false,
    };

    private static void Serve(Window window, TextBox[] boxes)
    {
        while (Console.ReadLine() is { } command)
        {
            Console.WriteLine(window.Dispatcher.Invoke(() =>
            {
                if (command == "read")
                {
                    return JsonSerializer.Serialize(boxes.Select(b => b.Text));
                }

                var box = boxes[command[^1] - '0'];
                Keyboard.Focus(box);
                box.CaretIndex = box.Text.Length;
                return "ok";
            }));
        }

        window.Dispatcher.Invoke(window.Close); // the run ended
    }
}
