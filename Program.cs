using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AgyPanel
{
    internal sealed class PanelSettings
    {
        public bool Custom = false;
        public string Url = "";
        public string ApiKey = "";
        public string ModelId = "";
        public string DisplayName = "";
        public string WireProtocol = "openai";
        public int MaxOutputTokens = 8192;
        public string ExePath = "";
        public bool UseProxy = false;
        public string Proxy = "";

        private static readonly JsonSerializerOptions JsonOps = new JsonSerializerOptions { WriteIndented = true, IncludeFields = true };

        public static string DetectExe()
        {
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };
            foreach (var root in roots)
            {
                if (string.IsNullOrEmpty(root)) continue;
                foreach (var sub in new[] { "antigravity", Path.Combine("Programs", "antigravity") })
                {
                    var p = Path.Combine(root, sub, "Antigravity.exe");
                    if (File.Exists(p)) return p;
                }
            }
            return "";
        }

        public static string StorePath =>
            Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "agy_panel.json");

        public static PanelSettings Load()
        {
            try
            {
                if (!File.Exists(StorePath)) return new PanelSettings();
                var s = JsonSerializer.Deserialize<PanelSettings>(File.ReadAllText(StorePath), JsonOps);
                return s ?? new PanelSettings();
            }
            catch { return new PanelSettings(); }
        }

        public void Save()
        {
            try
            {
                File.WriteAllText(StorePath,
                    JsonSerializer.Serialize(this, JsonOps));
            }
            catch { }
        }
    }

    internal static class AntigravityConfig
    {
        public static string ConfigPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "config", "config.json");

        public static JsonObject Read()
        {
            var p = ConfigPath;
            if (!File.Exists(p)) return new JsonObject();
            try
            {
                var n = JsonNode.Parse(File.ReadAllText(p));
                return n as JsonObject ?? new JsonObject();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("config.json 解析失败，已中止（不改动原文件）：" + ex.Message);
            }
        }

        public static void Write(JsonObject obj)
        {
            var p = ConfigPath;
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            var text = obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(p, text, new UTF8Encoding(false));
            JsonNode.Parse(File.ReadAllText(p));
        }

        public static void ApplyCustom(JsonObject root, PanelSettings s)
        {
            var gw = new JsonObject
            {
                ["enabled"] = true,
                ["url"] = NormalizeBase(s.Url),
                ["apiKey"] = s.ApiKey ?? "",
                ["wireProtocol"] = string.IsNullOrWhiteSpace(s.WireProtocol) ? "openai" : s.WireProtocol.Trim()
            };
            var entry = new JsonObject { ["modelId"] = s.ModelId.Trim() };
            if (!string.IsNullOrWhiteSpace(s.DisplayName)) entry["displayName"] = s.DisplayName.Trim();
            if (s.MaxOutputTokens > 0) entry["maxOutputTokens"] = s.MaxOutputTokens;

            root["gateway"] = gw;
            root["models"] = new JsonObject
            {
                ["defaultModelId"] = s.ModelId.Trim(),
                ["list"] = new JsonArray { entry }
            };
        }

        public static void ApplyNative(JsonObject root)
        {
            root.Remove("gateway");
            root.Remove("models");
        }

        public static string NormalizeBase(string raw)
        {
            var s = (raw ?? "").Trim();
            while (s.EndsWith("/")) s = s.Substring(0, s.Length - 1);
            if (s.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(0, s.Length - 3);
            return s;
        }
    }

    internal static class AntigravityProcess
    {
        public static void Close(bool log, Action<string> say)
        {
            var procs = Process.GetProcessesByName("Antigravity");
            if (procs.Length == 0) { say("反重力未在运行。"); return; }

            foreach (var p in procs)
            {
                try { p.CloseMainWindow(); } catch { }
            }

            var deadline = DateTime.Now.AddSeconds(12);
            while (DateTime.Now < deadline)
            {
                if (Process.GetProcessesByName("Antigravity").Length == 0)
                {
                    say("已正常关闭反重力。");
                    Thread.Sleep(600);
                    return;
                }
                Thread.Sleep(500);
            }

            foreach (var p in Process.GetProcessesByName("Antigravity"))
            {
                try { p.Kill(true); } catch { }
            }
            Thread.Sleep(1200);
            say("关闭超时，已强制结束残留进程。");
        }

        public static void Launch(PanelSettings s, Action<string> say)
        {
            if (!File.Exists(s.ExePath))
                throw new FileNotFoundException("找不到反重力主程序：" + s.ExePath);

            var psi = new ProcessStartInfo(s.ExePath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(s.ExePath)
            };
            if (s.UseProxy && !string.IsNullOrWhiteSpace(s.Proxy))
                psi.ArgumentList.Add("--proxy-server=" + s.Proxy.Trim());

            psi.Environment["NO_PROXY"] = "localhost,127.0.0.1";
            if (s.UseProxy && !string.IsNullOrWhiteSpace(s.Proxy))
            {
                psi.Environment["HTTP_PROXY"] = s.Proxy.Trim();
                psi.Environment["HTTPS_PROXY"] = s.Proxy.Trim();
                psi.Environment["ALL_PROXY"] = s.Proxy.Trim();
            }
            else
            {
                psi.Environment.Remove("HTTP_PROXY");
                psi.Environment.Remove("HTTPS_PROXY");
                psi.Environment.Remove("ALL_PROXY");
            }

            Process.Start(psi);
            say("反重力已启动" + (s.UseProxy && !string.IsNullOrWhiteSpace(s.Proxy) ? "（代理 " + s.Proxy + "）" : "（直连）") + "。");
        }

        public static int PortFromUrl(string url)
        {
            try
            {
                var u = new Uri(AntigravityConfig.NormalizeBase(url));
                return u.Port;
            }
            catch { return 0; }
        }

        public static bool PortAlive(int port)
        {
            if (port <= 0) return false;
            try
            {
                using var cli = new System.Net.Sockets.TcpClient();
                var ar = cli.BeginConnect("127.0.0.1", port, null, null);
                return ar.AsyncWaitHandle.WaitOne(1200) && cli.Connected;
            }
            catch { return false; }
        }
    }

    internal static class EndpointProbe
    {
        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(75)
        };

        public static async Task<string> Run(string url, string key, string model, Action<string> say)
        {
            var base2 = AntigravityConfig.NormalizeBase(url);
            if (base2.Length == 0) return "地址为空";
            var sb = new StringBuilder();

            sb.AppendLine("目标：" + base2);

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, base2 + "/v1/models");
                if (!string.IsNullOrWhiteSpace(key))
                    req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
                var resp = await Http.SendAsync(req);
                var text = await resp.Content.ReadAsStringAsync();
                sb.AppendLine("1) GET /v1/models -> " + (int)resp.StatusCode);
                sb.AppendLine("   " + SummarizeModels(text));
            }
            catch (Exception ex) { sb.AppendLine("1) GET /v1/models 失败：" + Short(ex.Message)); }

            try
            {
                var body = new JsonObject
                {
                    ["model"] = model,
                    ["messages"] = new JsonArray
                    {
                        new JsonObject { ["role"] = "user", ["content"] = "reply with PONG only" }
                    },
                    ["stream"] = false,
                    ["max_tokens"] = 16
                };
                var resp = await Post(base2, key, body);
                var text = await resp.Content.ReadAsStringAsync();
                sb.AppendLine("2) 纯文本对话 -> " + (int)resp.StatusCode + (resp.IsSuccessStatusCode ? " 可用" : " 异常"));
                if (!resp.IsSuccessStatusCode) sb.AppendLine("   " + Short(text));
            }
            catch (Exception ex) { sb.AppendLine("2) 纯文本对话 失败：" + Short(ex.Message)); }

            try
            {
                var body = new JsonObject
                {
                    ["model"] = model,
                    ["messages"] = new JsonArray
                    {
                        new JsonObject { ["role"] = "user", ["content"] = "list the files in the current directory" }
                    },
                    ["stream"] = false,
                    ["tools"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "function",
                            ["function"] = new JsonObject
                            {
                                ["name"] = "run_command",
                                ["description"] = "Run a shell command",
                                ["parameters"] = new JsonObject
                                {
                                    ["type"] = "object",
                                    ["properties"] = new JsonObject
                                    {
                                        ["CommandLine"] = new JsonObject { ["type"] = "string" },
                                        ["toolSummary"] = new JsonObject { ["type"] = "string" },
                                        ["WaitMsBeforeAsync"] = new JsonObject { ["type"] = "integer" }
                                    },
                                    ["required"] = new JsonArray { "CommandLine", "toolSummary", "WaitMsBeforeAsync" },
                                    ["additionalProperties"] = false
                                }
                            }
                        }
                    }
                };
                var resp = await Post(base2, key, body);
                var text = await resp.Content.ReadAsStringAsync();
                bool hasTool = text.Contains("\"tool_calls\"");
                sb.AppendLine("3) 工具调用 -> " + (int)resp.StatusCode +
                              (hasTool ? "  返回 tool_calls，反重力 agent 可用"
                                       : "  未返回 tool_calls，agent 模式会退化成纯聊天"));
                if (!hasTool && resp.IsSuccessStatusCode) sb.AppendLine("   " + Short(text));
                if (!resp.IsSuccessStatusCode) sb.AppendLine("   " + Short(text));
            }
            catch (Exception ex) { sb.AppendLine("3) 工具调用 失败：" + Short(ex.Message)); }

            return sb.ToString();
        }

        private static async Task<HttpResponseMessage> Post(string base2, string key, JsonObject body)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, base2 + "/v1/chat/completions")
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrWhiteSpace(key))
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            return await Http.SendAsync(req);
        }

        private static string SummarizeModels(string text)
        {
            try
            {
                var ids = JsonNode.Parse(text)?["data"]?.AsArray()
                    .Select(x => x?["id"]?.GetValue<string>())
                    .Where(x => x != null).Take(8).ToList();
                if (ids == null || ids.Count == 0) return Short(text);
                return string.Join(", ", ids) + " …";
            }
            catch { return Short(text); }
        }

        private static string Short(string s)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= 260 ? s : s.Substring(0, 260) + "…";
        }
    }

    internal sealed class MainWindow : Window
    {
        private readonly PanelSettings _s = PanelSettings.Load();
        private RadioButton _rbNative, _rbCustom;
        private TextBox _url, _key, _model, _display, _maxTok, _exe, _proxy;
        private ComboBox _proto;
        private CheckBox _useProxy;
        private TextBox _log;
        private Button _apply, _read, _probe;
        private bool _busy;

        public MainWindow()
        {
            Title = "反重力接口面板";
            Width = 760;
            Height = 720;
            MinWidth = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7));
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            BuildUi();
            FillFromSettings();
            Closing += (a, b) => { PushToSettings(); _s.Save(); };
        }

        private void BuildUi()
        {
            var root = new DockPanel { Margin = new Thickness(12) };

            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            _rbNative = new RadioButton { Content = "原生（账号套餐模型）", GroupName = "mode", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 22, 0), FontSize = 14 };
            _rbCustom = new RadioButton { Content = "自定义接口", GroupName = "mode", VerticalAlignment = VerticalAlignment.Center, FontSize = 14 };
            _rbNative.Checked += (a, b) => SetCustomEnabled();
            _rbCustom.Checked += (a, b) => SetCustomEnabled();
            head.Children.Add(_rbNative);
            head.Children.Add(_rbCustom);
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 10) };
            _apply = MakeButton("应用并重启反重力", true);
            _read = MakeButton("读取当前配置", false);
            _probe = MakeButton("接口自检", false);
            _apply.Click += async (a, b) => await DoApply();
            _read.Click += (a, b) => DoRead();
            _probe.Click += async (a, b) => await DoProbe();
            bar.Children.Add(_apply);
            bar.Children.Add(Spacer());
            bar.Children.Add(_read);
            bar.Children.Add(Spacer());
            bar.Children.Add(_probe);
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            var box = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xDB, 0xE0)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Background = Brushes.White
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            int row = 0;
            AddField(grid, ref row, "接口地址", out _url, "http://127.0.0.1:4000", "OpenAI 兼容接口的根地址。不要带 /v1，反重力自己会拼 /v1/chat/completions");
            AddField(grid, ref row, "API Key", out _key, "sk-...", "以 Bearer 头发出；接口不校验鉴权时留空也可以");
            AddField(grid, ref row, "模型 ID", out _model, "例如 deepseek-chat", "接口认识的模型名，会出现在反重力的模型选择器里");
            AddField(grid, ref row, "显示名称", out _display, "例如 DeepSeek Chat", "选择器里展示的名字，留空则直接用模型 ID");
            AddField(grid, ref row, "接口协议", out _proto, null);
            AddField(grid, ref row, "最大输出", out _maxTok, "8192", "写入 maxOutputTokens。不声明的话反重力只给 4096 的输出上限；填 0 表示不写");
            AddField(grid, ref row, "反重力路径", out _exe, "留空自动探测", "Antigravity.exe 的位置，探测顺序：LocalAppData / ProgramFiles 下的 antigravity 目录");
            AddField(grid, ref row, "代理地址", out _proxy, "http://127.0.0.1:7890", "启动反重力时附带的 --proxy-server 与 HTTP(S)_PROXY；本机地址始终走 NO_PROXY");
            _useProxy = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            AddField(grid, ref row, "走代理", _useProxy);

            box.Child = grid;
            DockPanel.SetDock(box, Dock.Top);
            root.Children.Add(box);

            _log = new TextBox
            {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 10, 0, 0),
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1F, 0x24)),
                Foreground = new SolidColorBrush(Color.FromRgb(0xD6, 0xD9, 0xDE)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8)
            };
            DockPanel.SetDock(_log, Dock.Top);
            var scroll = new Grid { VerticalAlignment = VerticalAlignment.Stretch };
            scroll.Children.Add(_log);
            root.LastChildFill = true;
            root.Children.Add(scroll);

            Content = root;
        }

        private static Button MakeButton(string text, bool primary)
        {
            var b = new Button
            {
                Content = text,
                Padding = new Thickness(14, 7, 14, 7),
                FontSize = 13,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            if (primary)
            {
                b.Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x73, 0xE8));
                b.Foreground = Brushes.White;
                b.BorderThickness = new Thickness(0);
                b.FontWeight = FontWeights.SemiBold;
            }
            return b;
        }

        private static FrameworkElement Spacer() => new Border { Width = 8 };

        private void AddField(Grid g, ref int row, string label, out TextBox input, string placeholder, string tip = null)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var lbl = new TextBlock
            {
                Text = label,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 8, 4),
                Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x63, 0x68))
            };
            Grid.SetRow(lbl, row); Grid.SetColumn(lbl, 0); g.Children.Add(lbl);

            var host = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            input = new TextBox
            {
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(6, 4, 6, 4),
                ToolTip = tip
            };
            host.Children.Add(input);

            if (!string.IsNullOrEmpty(placeholder))
            {
                var ph = new TextBlock
                {
                    Text = placeholder,
                    IsHitTestVisible = false,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(9, 0, 0, 0),
                    Foreground = new SolidColorBrush(Color.FromRgb(0xA6, 0xAD, 0xB5))
                };
                host.Children.Add(ph);
                var box = input;
                box.TextChanged += (a, e) =>
                {
                    ph.Visibility = string.IsNullOrEmpty(box.Text) ? Visibility.Visible : Visibility.Collapsed;
                };
            }

            Grid.SetRow(host, row); Grid.SetColumn(host, 1); g.Children.Add(host);
            row++;
        }

        private void AddField(Grid g, ref int row, string label, out ComboBox input, string tip)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var lbl = new TextBlock
            {
                Text = label,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 8, 4),
                Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x63, 0x68))
            };
            Grid.SetRow(lbl, row); Grid.SetColumn(lbl, 0); g.Children.Add(lbl);

            input = new ComboBox { Margin = new Thickness(0, 4, 0, 4), ToolTip = tip };
            input.Items.Add("openai");
            input.Items.Add("genai");
            Grid.SetRow(input, row); Grid.SetColumn(input, 1); g.Children.Add(input);
            row++;
        }

        private void AddField(Grid g, ref int row, string label, CheckBox input)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var lbl = new TextBlock
            {
                Text = label,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 8, 4),
                Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x63, 0x68))
            };
            Grid.SetRow(lbl, row); Grid.SetColumn(lbl, 0); g.Children.Add(lbl);
            Grid.SetRow(input, row); Grid.SetColumn(input, 1); g.Children.Add(input);
            row++;
        }

        private void FillFromSettings()
        {
            if (_s.Custom) _rbCustom.IsChecked = true; else _rbNative.IsChecked = true;
            _url.Text = _s.Url;
            _key.Text = _s.ApiKey;
            _model.Text = _s.ModelId;
            _display.Text = _s.DisplayName;
            _proto.SelectedItem = _proto.Items.Contains(_s.WireProtocol) ? _s.WireProtocol : "openai";
            _maxTok.Text = _s.MaxOutputTokens.ToString(CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(_s.ExePath)) _s.ExePath = PanelSettings.DetectExe();
            _exe.Text = _s.ExePath;
            _proxy.Text = _s.Proxy;
            _useProxy.IsChecked = _s.UseProxy;
            SetCustomEnabled();
            Say("就绪。当前写入目标：" + AntigravityConfig.ConfigPath);
        }

        private void PushToSettings()
        {
            _s.Custom = _rbCustom.IsChecked == true;
            _s.Url = _url.Text;
            _s.ApiKey = _key.Text;
            _s.ModelId = _model.Text;
            _s.DisplayName = _display.Text;
            _s.WireProtocol = _proto.SelectedItem as string ?? "openai";
            _s.MaxOutputTokens = ParseInt(_maxTok.Text);
            _s.ExePath = _exe.Text;
            _s.Proxy = _proxy.Text;
            _s.UseProxy = _useProxy.IsChecked == true;
        }

        private void SetCustomEnabled()
        {
            bool on = _rbCustom.IsChecked == true;
            foreach (var c in new Control[] { _url, _key, _model, _display, _proto, _maxTok })
                c.IsEnabled = on;
        }

        private static int ParseInt(string s)
        {
            return int.TryParse((s ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
        }

        private void Say(string line)
        {
            _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + line + Environment.NewLine);
            _log.CaretIndex = _log.Text.Length;
            _log.ScrollToEnd();
        }

        private void SetBusy(bool b)
        {
            _busy = b;
            _apply.IsEnabled = !b;
            _read.IsEnabled = !b;
            _probe.IsEnabled = !b;
            Cursor = b ? System.Windows.Input.Cursors.Wait : null;
        }

        private async Task DoApply()
        {
            if (_busy) return;
            PushToSettings();

            if (_s.Custom && string.IsNullOrWhiteSpace(_s.Url))
            {
                MessageBox.Show(this, "自定义模式必须填接口地址。", "提示");
                return;
            }
            if (_s.Custom && string.IsNullOrWhiteSpace(_s.ModelId))
            {
                MessageBox.Show(this, "自定义模式必须填模型 ID。", "提示");
                return;
            }
            _s.Save();
            SetBusy(true);
            try
            {
                var mode = _s.Custom ? "custom" : "native";
                Say("开始切换到 " + (_s.Custom ? "自定义接口" : "原生") + " …");

                await Task.Run(() =>
                {
                    AntigravityProcess.Close(true, Say0);
                    var cfg = AntigravityConfig.Read();
                    if (_s.Custom) AntigravityConfig.ApplyCustom(cfg, _s);
                    else AntigravityConfig.ApplyNative(cfg);
                    AntigravityConfig.Write(cfg);
                    Say0("已写入 config.json（gateway=" + (_s.Custom ? "on" : "off") + "）。");

                    if (_s.Custom)
                    {
                        int port = AntigravityProcess.PortFromUrl(_s.Url);
                        Say0(AntigravityProcess.PortAlive(port)
                            ? "接口 " + port + " 端口连通。"
                            : "警告：接口 " + port + " 端口连不上，反重力会全部请求失败。请先把你的接口服务跑起来，或用「接口自检」复查。");
                    }
                });

                AntigravityProcess.Launch(_s, Say0);
                Say("完成。");
            }
            catch (Exception ex)
            {
                Say("失败：" + ex.Message);
                MessageBox.Show(this, ex.Message, "切换失败");
            }
            finally { SetBusy(false); }
        }

        private void Say0(string line)
        {
            Dispatcher.Invoke(() => Say(line));
        }

        private void DoRead()
        {
            if (_busy) return;
            try
            {
                var cfg = AntigravityConfig.Read();
                var gw = cfg["gateway"] as JsonObject;
                bool on = gw?["enabled"]?.GetValue<bool>() == true;
                Say("当前 config.json：" + (on ? "自定义网关已启用" : "原生模式（无 gateway 块）"));
                if (!on) { _rbNative.IsChecked = true; return; }

                _rbCustom.IsChecked = true;
                _url.Text = gw["url"]?.GetValue<string>() ?? "";
                _key.Text = gw["apiKey"]?.GetValue<string>() ?? "";
                _proto.SelectedItem = "openai";
                if (gw["wireProtocol"] != null)
                {
                    var wp = gw["wireProtocol"].GetValue<string>();
                    if (_proto.Items.Contains(wp)) _proto.SelectedItem = wp;
                }
                var models = cfg["models"] as JsonObject;
                if (models != null)
                {
                    _model.Text = models["defaultModelId"]?.GetValue<string>() ?? "";
                    _display.Text = _model.Text;
                    var list = models["list"]?.AsArray();
                    var first = list != null && list.Count > 0 ? list[0] as JsonObject : null;
                    if (first != null)
                    {
                        if (first["displayName"] != null) _display.Text = first["displayName"].GetValue<string>();
                        if (first["maxOutputTokens"] != null) _maxTok.Text = first["maxOutputTokens"].GetValue<int>().ToString();
                    }
                }
                SetCustomEnabled();
                Say("已把生效中的自定义配置读回面板。");
            }
            catch (Exception ex) { Say("读取失败：" + ex.Message); }
        }

        private async Task DoProbe()
        {
            if (_busy) return;
            PushToSettings();
            var url = _url.Text;
            var key = _key.Text;
            var model = _model.Text;
            if (string.IsNullOrWhiteSpace(url)) { MessageBox.Show(this, "先填接口地址。", "提示"); return; }

            SetBusy(true);
            Say("接口自检中…");
            try
            {
                var report = await EndpointProbe.Run(url, key, model, Say0);
                Say(report);
            }
            catch (Exception ex) { Say("自检异常：" + ex.Message); }
            finally { SetBusy(false); }
        }
    }

    internal sealed class App : Application
    {
        [STAThread]
        public static void Main()
        {
            var app = new App();
            app.Run(new MainWindow());
        }
    }
}
