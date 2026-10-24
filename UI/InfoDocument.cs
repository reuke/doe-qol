using System.Collections.Generic;

namespace DoeQol.UI
{
    internal sealed class InfoDocument
    {
        public readonly string Key, Title, Caption;
        public readonly bool Russian = ModSettings.Current.Russian;
        public readonly List<Topic> Topics = new();
        internal sealed record Topic(string Title, string Value, string Text);

        public InfoDocument(string key, string title, string caption)
        { Key = key; Title = title; Caption = caption; }

        public void Add(string title, string value, string text)
        { Topics.Add(new Topic(title, value, text)); }

        public bool SameContent(InfoDocument other)
        {
            if (other == null || Russian != other.Russian || Key != other.Key || Title != other.Title || Caption != other.Caption ||
                Topics.Count != other.Topics.Count) return false;
            for (int i = 0; i < Topics.Count; i++)
                if (Topics[i] != other.Topics[i]) return false;
            return true;
        }
    }
}
