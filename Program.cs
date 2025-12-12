using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;
using static System.Net.WebRequestMethods;
using File = System.IO.File;


namespace StaticWebServer {


    // 配置结构
    class ServerConfig
    {
        public string Port { get; set; } = "7400";
        public string InputDirectory { get; set; } = Environment.CurrentDirectory;
        public string OutputDirectory { get; set; } = "";
    }

    class Program {
        // 主程序入口 - 顶级语句必须在所有类型和函数定义之前
        static HttpListener listener = new HttpListener();
        static string url = "";
        // 配置文件名
        const string ConfigFileName = "StaticWebServerConfig.json";

        static async Task Main(string[] args)
        {
            Console.OutputEncoding = UTF8Encoding.UTF8;
            try
            {
                // 加载配置
                ServerConfig config = LoadOrCreateConfig();
                
                string port = config.Port;
                string staticPath = config.InputDirectory;
                url = $"http://+:{port}/";
                
                listener.Prefixes.Add(url);
                listener.Start();
                
                // 获取本机所有 IPv4 地址
                var hostName = Dns.GetHostName();
                var hostEntry = Dns.GetHostEntry(hostName);
                var ipAddresses = hostEntry.AddressList
                    .Where(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    .Select(ip => ip.ToString())
                    .ToList();

                Console.WriteLine($"静态 Web 服务已启动");
                Console.WriteLine($"静态目录: {staticPath}");
                if (!string.IsNullOrEmpty(config.OutputDirectory))
                {
                    Console.WriteLine($"输出目录: {config.OutputDirectory}");
                }
                Console.WriteLine($"可访问的 URL:");
                Console.WriteLine($"  http://localhost:{port}/");
                foreach (var ip in ipAddresses)
                {
                    Console.WriteLine($"  http://{ip}:{port}/");
                }
                Console.WriteLine("按 Ctrl+C 退出服务...\n");

                // 启动目录同步任务：每3秒检查一次
                if (!string.IsNullOrEmpty(config.OutputDirectory))
                {
                    _ = Task.Run(async () =>
                    {
                        while (listener.IsListening)
                        {
                            SyncDirectories(config.InputDirectory, config.OutputDirectory);
                            await Task.Delay(3000); // 3秒间隔
                        }
                    });
                    Console.WriteLine("已启动目录同步功能，每3秒检查一次输入输出目录是否一致...\n");
                }

                while (listener.IsListening)
                {
                    try
                    {
                        HttpListenerContext context = await listener.GetContextAsync();
                        _ = Task.Run(() => HandleRequest(context, staticPath, config));
                    }
                    catch (HttpListenerException)
                    {
                        break; // 服务已停止
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"启动失败: {ex.Message}");
                Console.WriteLine("请尝试以管理员身份运行此程序。");
            }
            finally
            {
                listener.Stop();
                listener.Close();
            }

            }
        // 函数定义必须在顶级语句之后

        // 加载或创建配置
        static ServerConfig LoadOrCreateConfig()
        {
            ServerConfig config;
            if (File.Exists(ConfigFileName))
            {
                try
                {
                    string jsonContent = File.ReadAllText(ConfigFileName);
                    config = JsonSerializer.Deserialize<ServerConfig>(jsonContent);
                    if (config == null)
                    {
                        Console.WriteLine("配置文件损坏，正在创建新的配置文件...");
                        config = CreateDefaultConfig();
                        SaveConfig(config);
                    }
                    else
                    {
                        // 检查配置完整性
                        if (string.IsNullOrEmpty(config.Port))
                        {
                            Console.WriteLine("端口配置缺失，使用默认值...");
                            config.Port = "7400";
                        }
                        if (string.IsNullOrEmpty(config.InputDirectory))
                        {
                            Console.WriteLine("静态目录配置缺失，使用默认值...");
                            config.InputDirectory = Environment.CurrentDirectory;
                        }
                        // 保存更新后的配置
                        SaveConfig(config);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"读取配置文件错误: {ex.Message}，正在创建新的配置文件...");
                    config = CreateDefaultConfig();
                    SaveConfig(config);
                }
            }
            else
            {
                Console.WriteLine("未找到配置文件，正在创建新的配置文件...");
                config = CreateDefaultConfig();
                SaveConfig(config);
                // 提示用户输入配置
                PromptUserForConfig(config);
                SaveConfig(config);
            }
            return config;
        }

        // 创建默认配置
        static ServerConfig CreateDefaultConfig()
        {
            return new ServerConfig
            {
                Port = "7400",
                InputDirectory = Environment.CurrentDirectory,
                OutputDirectory = ""
            };
        }

        // 保存配置
        static void SaveConfig(ServerConfig config)
        {
            string jsonContent = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigFileName, jsonContent);
            Console.WriteLine($"配置已保存到 {ConfigFileName}");
        }

        // 提示用户输入配置
        static void PromptUserForConfig(ServerConfig config)
        {
            Console.WriteLine("请输入服务器配置（直接按回车使用默认值）：");
            
            Console.Write($"端口 (默认: {config.Port}): ");
            string? input = Console.ReadLine();
            if (!string.IsNullOrEmpty(input))
            {
                config.Port = input;
            }
            
            Console.Write($"静态目录 (默认: {config.InputDirectory}): ");
            input = Console.ReadLine();
            if (!string.IsNullOrEmpty(input))
            {
                if (Directory.Exists(input))
                {
                    config.InputDirectory = input;
                }
                else
                {
                    Console.WriteLine("目录不存在，使用默认值");
                }
            }
            
            Console.Write($"输出目录 (默认: 无): ");
            input = Console.ReadLine();
            if (!string.IsNullOrEmpty(input))
            {
                if (Directory.Exists(input))
                {
                    config.OutputDirectory = input;
                }
                else
                {
                    Console.WriteLine("目录不存在，使用默认值");
                }
            }
            
            Console.WriteLine();
        }

        static async Task HandleRequest(HttpListenerContext context, string rootPath, ServerConfig config)
        {
            HttpListenerRequest request = context.Request;
            HttpListenerResponse response = context.Response;

            string rawUrl = request.RawUrl ?? "/";
            string pathWithoutQuery = rawUrl.Split('?')[0];

            // 解码URL编码的字符（如空格会被编码为%20）
            string decodedPath = Uri.UnescapeDataString(pathWithoutQuery);

            // 规范化路径：统一转为本地路径格式
            string localPath = decodedPath
                .Replace('/', Path.DirectorySeparatorChar)
                .TrimStart(Path.DirectorySeparatorChar);

            // 防止路径穿越
            if (localPath.Contains("..") || localPath.StartsWith(Path.DirectorySeparatorChar.ToString()))
            {
                SendErrorResponse(response, "非法路径", 403);
                return;
            }

            string fullPath = Path.Combine(rootPath, localPath);

            // 如果以 / 结尾，视为目录；否则检查是否为文件
            bool isDirectoryRequest = pathWithoutQuery.EndsWith("/");

            // 支持 HEAD 请求
            if (request.HttpMethod.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
            {
                if (Directory.Exists(fullPath))
                {
                    string indexPath = Path.Combine(fullPath, "index.html");
                    if (File.Exists(indexPath))
                    {
                        // 返回 index.html 的 HEAD
                        response.ContentType = GetMimeType(".html");
                        response.ContentLength64 = new FileInfo(indexPath).Length;
                    }
                    else
                    {
                        // 目录无 index.html，返回 404
                        response.StatusCode = 404;
                    }
                }
                else if (File.Exists(fullPath))
                {
                    FileInfo fileInfo = new FileInfo(fullPath);
                    response.ContentType = GetMimeType(Path.GetExtension(fullPath));
                    response.ContentLength64 = fileInfo.Length;
                    // 添加Last-Modified响应头
                    response.AddHeader("Last-Modified", fileInfo.LastWriteTimeUtc.ToString("R"));
                }
                else
                {
                    response.StatusCode = 404;
                }

                response.Close(); // HEAD 不返回 body
                return;
            }

            if (Directory.Exists(fullPath))
            {
                // 目录请求
                string indexPath = Path.Combine(fullPath, "index.html");
                if (File.Exists(indexPath))
                {
                    // 有 index.html，返回它
                    await ServeFile(response, indexPath);
                    return;
                }
                else
                {
                    // 否则列出目录
                    await ListDirectory(response, fullPath, rootPath, pathWithoutQuery);
                    return;
                }
            }
            else if (File.Exists(fullPath))
            {
                // 请求的是文件
                await ServeFile(response, fullPath);
                return;
            }
            else
            {
                // 路径不存在
                SendErrorResponse(response, "未找到", 404);
                return;
            }
        }

        static async Task ServeFile(HttpListenerResponse response, string filePath)
        {
            try
            {
                FileInfo fileInfo = new FileInfo(filePath);
                byte[] buffer = await File.ReadAllBytesAsync(filePath);
                string mimeType = GetMimeType(Path.GetExtension(filePath));

                // 添加Last-Modified响应头
                response.AddHeader("Last-Modified", fileInfo.LastWriteTimeUtc.ToString("R"));
                
                response.ContentType = mimeType;
                response.ContentLength64 = buffer.Length;
                await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
            }
            catch (Exception ex)
            {
                SendErrorResponse(response, "内部服务器错误", 500);
                Console.WriteLine($"Error serving file {filePath}: {ex.Message}");
            }
            finally
            {
                response.Close();
            }
        }

        static async Task ListDirectory(HttpListenerResponse response, string dirPath, string rootPath, string requestPath)
        {
            try
            {
                string relativePath = dirPath.Replace(rootPath, "").TrimEnd('/');
                string title = string.IsNullOrEmpty(relativePath) ? "根目录" : $"目录: {relativePath}";

                // 构建父目录链接
                string parentLink = "";
                if (!string.IsNullOrEmpty(relativePath))
                {
                    string parent = Path.GetDirectoryName(relativePath.TrimEnd('/'));
                    parentLink = $"<p><a href=\"{(string.IsNullOrEmpty(parent) ? "/" : parent + "/")}\">📁 .. (上级目录)</a></p>";
                }

                var dirs = Directory.GetDirectories(dirPath)
                                    .Select(d => new { Name = Path.GetFileName(d), IsDir = true })
                                    .OrderBy(x => x.Name);
                var files = Directory.GetFiles(dirPath)
                                    .Select(f => new { Name = Path.GetFileName(f), IsDir = false })
                                    .OrderBy(x => x.Name);

                var allItems = dirs.Concat(files).ToList();

                var sb = new StringBuilder();
                sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\">");
                sb.Append("<title>目录列表</title>");
                sb.Append("<style>");
                sb.Append("body { font-family: sans-serif; margin: 20px; }");
                sb.Append("table { border-collapse: collapse; width: 100%; }");
                sb.Append("th, td { text-align: left; padding: 8px; border-bottom: 1px solid #ddd; }");
                sb.Append("tr:hover { background-color: #f5f5f5; }");
                sb.Append("a { text-decoration: none; color: #0066cc; }");
                sb.Append("a:hover { text-decoration: underline; }");
                sb.Append("</style></head><body>");
                sb.Append($"<h2>{title}</h2>");
                sb.Append(parentLink);
                sb.Append("<table><thead><tr><th>名称</th><th>类型</th><th>大小</th></tr></thead><tbody>");

                if (allItems.Count == 0)
                {
                    sb.Append("<tr><td colspan=\"3\">此目录为空</td></tr>");
                }
                else
                {
                    foreach (var item in allItems)
                    {
                        string itemPath = $"{relativePath}/{item.Name}".Replace("\\", "/");
                        string displayPath = item.IsDir ? item.Name + "/" : item.Name;
                        string type = item.IsDir ? "📁 目录" : "📄 文件";
                        string size = item.IsDir ? "-" : FormatFileSize(new FileInfo(Path.Combine(dirPath, item.Name)).Length);

                        sb.Append($"<tr><td><a href=\"{itemPath}\">{displayPath}</a></td><td>{type}</td><td>{size}</td></tr>");
                    }
                }

                sb.Append("</tbody></table>");
                sb.Append("</body></html>");

                string html = sb.ToString();
                byte[] buffer = Encoding.UTF8.GetBytes(html);

                response.ContentType = "text/html; charset=utf-8";
                response.ContentLength64 = buffer.Length;
                await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
            }
            catch (Exception ex)
            {
                SendErrorResponse(response, "无法列出目录", 500);
                Console.WriteLine($"Directory listing error: {ex.Message}");
            }
            finally
            {
                response.Close();
            }
        }

        static void SendErrorResponse(HttpListenerResponse response, string message, int statusCode)
        {
            response.StatusCode = statusCode;
            byte[] buffer = Encoding.UTF8.GetBytes($"<h1>{statusCode} {message}</h1>");
            response.ContentType = "text/html; charset=utf-8";
            response.ContentLength64 = buffer.Length;
            response.OutputStream.Write(buffer, 0, buffer.Length);
            response.Close();
        }

        static string GetMimeType(string extension)
        {
            return extension.ToLowerInvariant() switch
            {
                ".html" or ".htm" => "text/html",
                ".css" => "text/css",
                ".js" => "application/javascript",
                ".json" => "application/json",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".gif" => "image/gif",
                ".svg" => "image/svg+xml",
                ".ico" => "image/x-icon",
                ".txt" => "text/plain",
                ".pdf" => "application/pdf",
                ".woff" => "font/woff",
                ".woff2" => "font/woff2",
                ".mp4" => "video/mp4",
                ".webm" => "video/webm",
                _ => "application/octet-stream"
            };
        }

        static string FormatFileSize(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB" };
            double size = bytes;
            int unit = 0;
            while (size >= 1024 && unit < units.Length - 1)
            {
                size /= 1024;
                unit++;
            }
            return $"{size:0.##} {units[unit]}";
        }

        // 目录同步方法：每3秒检查一次输入和输出目录是否一致
        static void SyncDirectories(string inputDir, string outputDir)
        {
            if (string.IsNullOrEmpty(inputDir) || string.IsNullOrEmpty(outputDir))
                return;

            try
            {
                // 确保输出目录存在
                if (!Directory.Exists(outputDir))
                {
                    Directory.CreateDirectory(outputDir);
                    Console.WriteLine($"创建输出目录: {outputDir}");
                }

                // 遍历输入目录中的所有子目录，确保输出目录也有相同的目录结构（包括空目录）
                foreach (string inputSubDir in Directory.GetDirectories(inputDir, "*", SearchOption.AllDirectories))
                {
                    // 获取相对于输入目录的路径
                    string relativePath = inputSubDir.Substring(inputDir.Length).TrimStart(Path.DirectorySeparatorChar);
                    string outputSubDir = Path.Combine(outputDir, relativePath);

                    // 确保输出目录存在
                    if (!Directory.Exists(outputSubDir))
                    {
                        Directory.CreateDirectory(outputSubDir);
                        Console.WriteLine($"创建子目录: {outputSubDir}");
                    }
                }

                // 遍历输入目录中的所有文件（包括没有扩展名的文件）
                foreach (string filePath in Directory.GetFiles(inputDir, "*", SearchOption.AllDirectories))
                {
                    // 获取相对于输入目录的路径
                    string relativePath = filePath.Substring(inputDir.Length).TrimStart(Path.DirectorySeparatorChar);
                    string outputFilePath = Path.Combine(outputDir, relativePath);
                    
                    // 注意：这里不再需要创建目录，因为上面的代码已经确保了所有子目录存在

                    FileInfo inputFileInfo = new FileInfo(filePath);
                    bool needUpdate = false;

                    if (!File.Exists(outputFilePath))
                    {
                        // 输出目录中不存在该文件，需要复制
                        needUpdate = true;
                    }
                    else
                    {
                        // 比较文件的最后修改时间和大小
                        FileInfo outputFileInfo = new FileInfo(outputFilePath);
                        if (inputFileInfo.LastWriteTime != outputFileInfo.LastWriteTime ||
                            inputFileInfo.Length != outputFileInfo.Length)
                        {
                            needUpdate = true;
                        }
                    }

                    if (needUpdate)
                    {
                        // 复制文件并保留原始的最后修改时间
                        File.Copy(filePath, outputFilePath, true);
                        File.SetLastWriteTime(outputFilePath, inputFileInfo.LastWriteTime);
                        Console.WriteLine($"更新文件: {relativePath}");
                    }
                }


            }
            catch (Exception ex)
            {
                Console.WriteLine($"目录同步错误: {ex.Message}");
            }
        }

    }

}