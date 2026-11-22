namespace PersonalAssistant.VoiceChat.Core.Face;

/// <summary>What the face is doing.</summary>
public enum FaceState { Idle, Listening, Thinking, Speaking }

/// <summary>Picks the face's state. One state at a time, the first that applies: speaking (the assistant's voice or
/// a replayed answer playing), listening (a recording, speech detected while listening hands-free, or the user's own
/// recorded question being replayed), thinking (an answer or transcription being generated), otherwise idle.</summary>
public static class FaceStates
{
    public static FaceState Choose(MouthSnapshot heard, bool isRecording, bool speechDetected, bool isProcessing)
    {
        if (heard.AssistantRecent) return FaceState.Speaking;
        if (isRecording || speechDetected || heard.UserAudio) return FaceState.Listening;
        if (isProcessing) return FaceState.Thinking;
        return FaceState.Idle;
    }
}
