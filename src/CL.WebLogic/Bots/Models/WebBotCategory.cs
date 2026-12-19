namespace CL.WebLogic.Bots.Models;

/// <summary>What a crawler does with a site, which decides the <c>robots.txt</c> preset it falls under.</summary>
public enum WebBotCategory
{
    /// <summary>Search engine indexing (Googlebot, Bingbot).</summary>
    Search,

    /// <summary>Indexing for AI search answers that link back (OAI-SearchBot, PerplexityBot).</summary>
    AiSearch,

    /// <summary>Fetches made for a person asking an AI assistant right now (ChatGPT-User, Claude-User).</summary>
    AiUser,

    /// <summary>Collecting content to train AI models (GPTBot, ClaudeBot, Google-Extended, CCBot).</summary>
    AiTraining,

    /// <summary>Anything else.</summary>
    Other
}
