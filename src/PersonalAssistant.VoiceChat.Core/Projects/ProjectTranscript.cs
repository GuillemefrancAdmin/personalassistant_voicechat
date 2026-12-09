using System.Globalization;
using System.Text;
using PersonalAssistant.VoiceChat.Core.History;

namespace PersonalAssistant.VoiceChat.Core.Projects;

public static class ProjectTranscript
{
    public static string Render(SavedConversation conversation)
    {
        var text = new StringBuilder();
        text.AppendLine("# Conversation");
        text.AppendLine();
        text.Append("Titre : ").AppendLine(conversation.Title);
        text.Append("Identifiant : ").AppendLine(conversation.Id);
        foreach (var entry in conversation.Entries.OrderBy(e => e.Number))
        {
            text.AppendLine();
            text.Append("## ").Append(entry.Number).Append(" — ")
                .AppendLine(entry.Time.ToString("O", CultureInfo.InvariantCulture));
            if (entry.IsExchange)
            {
                if (!string.IsNullOrEmpty(entry.Question)) text.AppendLine().AppendLine("Question :").AppendLine(entry.Question);
                if (!string.IsNullOrEmpty(entry.Answer)) text.AppendLine().AppendLine("Réponse :").AppendLine(entry.Answer);
            }
            else if (!string.IsNullOrEmpty(entry.Text))
                text.AppendLine().AppendLine("Transcription :").AppendLine(entry.Text);
        }
        return text.ToString();
    }
}
