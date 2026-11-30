using System;
using System.Collections.Generic;
using VibanOS.Core;
using VibanOS.Processes;

namespace VibanOS.Ipc
{
    public class Message
    {
        public int From;
        public int To;
        public string Text = "";
        public DateTime Time;

        internal Process WaitingSender;
        internal bool Received;
    }

    /// <summary>
    /// Begrenzte FIFO-Warteschlange eines Prozesses (VIB-13).
    /// </summary>
    public class Mailbox
    {
        public const int Capacity = 8;

        public readonly List<Message> Messages = new List<Message>();
        private readonly List<Process> waitingForSpace = new List<Process>();
        private Process waitingReceiver;

        /// <summary>Holt die älteste Nachricht ab, ohne zu blockieren. null, wenn keine da ist.</summary>
        public Message TryReceive()
        {
            if (Messages.Count == 0) return null;
            Message m = Messages[0];
            Messages.RemoveAt(0);
            m.Received = true;
            if (m.WaitingSender != null) OS.Processes.Unblock(m.WaitingSender);
            foreach (Process sender in waitingForSpace) OS.Processes.Unblock(sender);
            return m;
        }

        /// <summary>Der laufende Prozess wartet auf eine Nachricht in seiner eigenen Mailbox.</summary>
        public Message Receive()
        {
            Process current = OS.Processes.Current;
            if (current == null || current.Mailbox != this)
                throw new InvalidOperationException("Receive braucht die Mailbox des laufenden Prozesses.");

            waitingReceiver = current;
            try
            {
                while (true)
                {
                    Message message = TryReceive();
                    if (message != null) return message;
                    OS.Processes.Block(current);
                }
            }
            finally { waitingReceiver = null; }
        }

        /// <summary>Asynchrones Senden. false, wenn es den Empfänger nicht (mehr) gibt oder seine Mailbox voll ist.</summary>
        public static bool Send(int from, int to, string text)
        {
            Process target = OS.Processes.Get(to);
            if (target == null || target.State == ProcessState.Terminated || target.Mailbox.Messages.Count >= Capacity) return false;
            target.Mailbox.Enqueue(from, to, text, null);
            return true;
        }

        /// <summary>Wartet auf Platz und danach darauf, dass der Empfänger diese Nachricht abholt.</summary>
        public static bool SendSync(int to, string text)
        {
            Process sender = OS.Processes.Current;
            Process target = OS.Processes.Get(to);
            if (sender == null || target == null || target == sender || target.Passive || target.State == ProcessState.Terminated) return false;

            Mailbox inbox = target.Mailbox;
            if (inbox.Messages.Count >= Capacity)
            {
                inbox.waitingForSpace.Add(sender);
                try
                {
                    while (inbox.Messages.Count >= Capacity && target.State != ProcessState.Terminated)
                        OS.Processes.Block(sender);
                }
                finally { inbox.waitingForSpace.Remove(sender); }
            }

            if (target.State == ProcessState.Terminated) return false;
            Message message = inbox.Enqueue(sender.Id, to, text, sender);
            // Ein fremdes unblock kann den Sender wecken, bevor die Nachricht abgeholt wurde.
            while (!message.Received && target.State != ProcessState.Terminated)
                OS.Processes.Block(sender);
            return message.Received;
        }

        private Message Enqueue(int from, int to, string text, Process sender)
        {
            Message message = new Message { From = from, To = to, Text = text, Time = DateTime.Now, WaitingSender = sender };
            Messages.Add(message);
            if (waitingReceiver != null) OS.Processes.Unblock(waitingReceiver);
            return message;
        }

        // Beim Ende des Empfängers gibt SendSync false zurück, wenn die Abholung noch aussteht.
        internal void Close()
        {
            foreach (Message message in Messages)
                if (message.WaitingSender != null) OS.Processes.Unblock(message.WaitingSender);
            Messages.Clear();
            foreach (Process sender in waitingForSpace) OS.Processes.Unblock(sender);
            waitingForSpace.Clear();
        }
    }
}
