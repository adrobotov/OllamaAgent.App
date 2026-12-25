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
    public const int MaxSummaryTools = 8;

    // Context usage indicator: warn once the prompt reaches this share of the context window.
    public const double ContextWarningRatio = 0.85;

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

    // Generation options stored in AgentSettings. Null means "use the model default"; explicit values are
    // clamped to these bounds so a typo cannot send a nonsensical sampling parameter to Ollama.
    public const double MinTemperature = 0;
    public const double MaxTemperature = 2;
    public const double MinTopP = 0;
    public const double MaxTopP = 1;
    public const int MinNumContext = 128;
    public const int MaxNumContext = 131_072;
    public const int MinNumPredict = 1;
    public const int MaxNumPredict = 131_072;
    public const int MinSeed = 0;
    public const int MaxSystemPromptLength = 8000;

    // Multimodal messages. Images travel as base64; text attachments are inlined into the message content
    // with a marker. The bounds keep one request inside the context window and the conversation file:
    // MaxImagesTotalBytes is raw bytes, so base64 (4/3 of it) stays well under MaxConversationFileBytes.
    public const int MaxImagesPerMessage = 4;
    public const int MaxImageBytes = 2 * 1024 * 1024;
    public const int MaxImagesTotalBytes = 4 * 1024 * 1024;
    public const int MaxAttachmentsPerMessage = 4;
    public const int MaxAttachmentBytes = 64 * 1024;
    public const int MaxAttachmentTotalBytes = 256 * 1024;
}
