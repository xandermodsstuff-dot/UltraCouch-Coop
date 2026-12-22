using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Testing tool, off unless "TestBridge" is on in the config. A TCP server on 127.0.0.1 that takes one command
    /// per line and answers with one line of JSON. Commands run on Unity's main thread between frames.
    /// Only programs on this PC can reach it. tools\bridge.py is the client.
    /// </summary>
    internal class DevBridge : MonoBehaviour
    {
        private sealed class Request
        {
            public string Line;
            public string Reply;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim();
        }

        private static readonly Dictionary<string, Func<string[], object>> Commands = new Dictionary<string, Func<string[], object>>(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentQueue<Request> queue = new ConcurrentQueue<Request>();
        private TcpListener listener;
        private volatile bool running;

        /// <summary>Adds a bridge command. The handler gets the words after the command name.</summary>
        public static void Register(string name, Func<string[], object> handler)
        {
            Commands[name] = handler;
        }

        private void Start()
        {
            // Without this the game stops updating while another window has focus, and every command would hang.
            Application.runInBackground = true;
            DevCommands.RegisterAll();
            this.listener = new TcpListener(IPAddress.Loopback, ModConfig.DevBridgePort.Value);
            this.listener.Start();
            this.running = true;
            new Thread(this.AcceptLoop) { IsBackground = true, Name = "SplitscreenBridge" }.Start();
            Plugin.Log.LogInfo($"Test bridge listening on 127.0.0.1:{ModConfig.DevBridgePort.Value}");
        }

        private void OnDestroy()
        {
            this.running = false;
            this.listener?.Stop();
        }

        private void AcceptLoop()
        {
            while (this.running)
            {
                TcpClient client;
                try
                {
                    client = this.listener.AcceptTcpClient();
                }
                catch (Exception)
                {
                    return;
                }
                new Thread(() => this.Serve(client)) { IsBackground = true }.Start();
            }
        }

        private void Serve(TcpClient client)
        {
            using (client)
            using (NetworkStream stream = client.GetStream())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
            using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" })
            {
                string line;
                while (this.running && (line = reader.ReadLine()) != null)
                {
                    Request request = new Request { Line = line };
                    this.queue.Enqueue(request);
                    bool done = request.Done.Wait(TimeSpan.FromSeconds(60));
                    writer.WriteLine(done ? request.Reply : "{\"error\":\"timeout: the game didn't run the command within 60 s\"}");
                }
            }
        }

        private void Update()
        {
            DevInput.Tick();
            DevKeyboardCommands.Tick();
            while (this.queue.TryDequeue(out Request request))
            {
                request.Reply = this.Run(request.Line);
                request.Done.Set();
            }
        }

        private string Run(string line)
        {
            string[] words = Split(line);
            if (words.Length == 0)
            {
                return "{\"error\":\"empty command\"}";
            }
            if (!Commands.TryGetValue(words[0], out Func<string[], object> handler))
            {
                return JsonConvert.SerializeObject(new { error = "unknown command " + words[0], commands = Commands.Keys });
            }
            try
            {
                string[] args = new string[words.Length - 1];
                Array.Copy(words, 1, args, 0, args.Length);
                return JsonConvert.SerializeObject(new { ok = handler(args) }, new JsonSerializerSettings { ReferenceLoopHandling = ReferenceLoopHandling.Ignore });
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Bridge command '{line}' failed: {e}");
                return JsonConvert.SerializeObject(new { error = e.GetType().Name + ": " + e.Message });
            }
        }

        /// <summary>Splits on spaces, keeping "quoted words" together.</summary>
        private static string[] Split(string line)
        {
            List<string> words = new List<string>();
            StringBuilder current = new StringBuilder();
            bool quoted = false;
            foreach (char c in line.Trim())
            {
                if (c == '"')
                {
                    quoted = !quoted;
                }
                else if (c == ' ' && !quoted)
                {
                    if (current.Length > 0)
                    {
                        words.Add(current.ToString());
                        current.Clear();
                    }
                }
                else
                {
                    current.Append(c);
                }
            }
            if (current.Length > 0)
            {
                words.Add(current.ToString());
            }
            return words.ToArray();
        }
    }
}
