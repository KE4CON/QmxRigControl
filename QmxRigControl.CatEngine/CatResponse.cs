namespace QmxRigControl.CatEngine;

/// <summary>One ';'-terminated message from the radio, split into its command code and payload.</summary>
/// <param name="Command">Two-letter command code (e.g. "FA"), or "?" for an error reply.</param>
/// <param name="Payload">Everything after the code, without the ';' (may be empty).</param>
public sealed record CatResponse(string Command, string Payload)
{
    public bool IsError => Command == CatCommands.ErrorReply;

    public override string ToString() => Command + Payload + CatCommands.Terminator;
}
