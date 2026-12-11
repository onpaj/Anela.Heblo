namespace Anela.Heblo.Application.Features.KnowledgeBase;

public class SmartsuppLearningOptions
{
    public int SettleDelayHours { get; set; } = 24;

    public int MaxConversationsPerRun { get; set; } = 300;

    public string RelevanceModel { get; set; } = "claude-haiku-5-5";

    /// <summary>
    /// Prompt asking the model whether a chat transcript contains skincare/product advice.
    /// The transcript is appended after a newline. Expected answer: ANO / NE.
    /// </summary>
    public string RelevancePrompt { get; set; } =
        "Posuď přepis zákaznického chatu e-shopu s přírodní kosmetikou. Odpověz jediným slovem ANO, pokud chat obsahuje radu nebo informaci o péči o pleť či vlasy, o produktech, jejich složení, použití nebo účincích. Odpověz NE, pokud jde jen o doručení, stav objednávky, platbu, fakturu, reklamaci zásilky, pozdrav bez obsahu nebo jinou logistiku.";
}
