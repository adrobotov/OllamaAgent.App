namespace OllamaAgent.App;

/// <summary>
/// Shared constants used across the application.
/// </summary>
public static class Constants
{
    // AgentOrchestrator
    public const int MaxToolCallTurns = 8;
    public const int DefaultMaxHistoryMessages = 100;
    public const int MinimumHistoryMessages = 2;
    public const int MaxSummaryUserMessages = 5;
    public const int MaxSummaryLength = 200;

    // AgentTools
    public const int MaxProjectEntries = 200;
    public const int MaxDocsSearchResults = 500;
    public const int MaxDocsSearchMatches = 50;
    public const int MaxIndexedDocumentBytes = 1024 * 1024; // 1 MB per document in the FTS index
    public const int MaxFilesystemListing = 100;
    public const int MaxProcessListing = 200;
    public const int MaxWebSearchTopics = 8;
    public const int DefaultMaxOutputLength = 32_000;
    public const int MinMaxOutputLength = 1;
    public const int MaxMaxOutputLength = 1_000_000;
    public const int DefaultCommandTimeoutSeconds = 30;
    public const int DefaultWebSearchTimeoutSeconds = 15;
    public const int MinCommandTimeoutSeconds = 1;
    public const int MaxCommandTimeoutSeconds = 3600;

    // OllamaStreamingParser
    public const int MaxPendingBufferCharacters = 1024 * 1024;

    // HttpClientProvider transport bounds. ResponseHeadersReadTimeout must stay generous: Ollama
    // keeps the connection waiting while it loads a model before the first byte of the response.
    public static readonly TimeSpan HttpConnectTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan HttpResponseHeadersReadTimeout = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan HttpReadDataTimeout = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan ChatRequestTimeout = TimeSpan.FromMinutes(60);

    // WorkflowJournal
    public const int MaxWorkflowEntries = 200;
    public const int MaxWorkflowSummaryLength = 240;

    // ConversationStore
    public const int MaxConversationFileBytes = 10 * 1024 * 1024; // 10 MB
    public const int MaxDisplayNameLength = 60;
    public const int MaxDisplayNameTruncatedLength = 57;
    public const int MaxConversationNameLength = 64;

    // ToolPolicy
    public const int MinHistoryMessagesForPolicy = 2;
    public const int MaxHistoryMessagesForPolicy = 1000;

    // External (MCP) tools. Ollama accepts the same bounded name shape as OpenAI, so a server name and a
    // tool name have to be flattened into one identifier of at most 64 characters.
    public const int MaxToolNameLength = 64;
    public const int MaxMcpServerNameLength = 24;
    public const string ExternalToolSeparator = "__";
    public const int DefaultMcpToolTimeoutSeconds = 120;

    // Budget for one request. A server that advertises hundreds of tools would push the prompt past the
    // context window before the model sees a single user message, so the run sends the first tools in the
    // registry order and the rest stay available through the per-server allowlist.
    public const int MaxToolsPerRequest = 64;
}
