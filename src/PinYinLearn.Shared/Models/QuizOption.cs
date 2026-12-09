using CommunityToolkit.Mvvm.ComponentModel;

namespace PinYinLearn.Shared.Models;

public partial class QuizOption : ObservableObject
{
    public string Text { get; init; } = string.Empty;
    public bool IsCorrect { get; init; }

    [ObservableProperty]
    private string state = "none";
}
