using System;
using System.IO;
using System.Text;
using System.Linq;

class cutter15
{
	// 配置参数
	private const long MaxSizeBytes = 15L * 1024 * 1024; // 15MB
	private const int SampleLinesForEstimation = 1000;
	private const int ProgressReportInterval = 100000; // 每10万行报告一次

	static int Main(string[] args)
	{
		// 命令行参数解析
		if (args.Length < 2 || args.Contains("--help") || args.Contains("-h"))
		{
			Console.WriteLine("用法: CSVReducer <输入文件.csv> <输出文件.csv> [--header]");
			Console.WriteLine("  --header  : 表示CSV文件包含标题行（默认启用）");
			Console.WriteLine("示例: CSVReducer large.csv small.csv");
			return 1;
		}

		string inputFile = args[0];
		string outputFile = args[1];
		bool hasHeader = args.Contains("--header") || true; // 默认认为有标题

		try
		{
			// 1. 验证输入
			if (!File.Exists(inputFile))
			{
				Console.Error.WriteLine($"错误：输入文件不存在: {inputFile}");
				return 1;
			}

			var inputInfo = new FileInfo(inputFile);
			if (inputInfo.Length == 0)
			{
				Console.Error.WriteLine("错误：输入文件为空");
				return 1;
			}

			Console.WriteLine($"输入文件大小: {inputInfo.Length / 1024 / 1024} MB");
			Console.WriteLine("正在估算文件结构...");

			// 2. 估算行大小（使用字节流而非解码后的字符串，更准确）
			double avgLineSize = EstimateAverageLineSize(inputFile, SampleLinesForEstimation);
			Console.WriteLine($"估算平均每行大小: {avgLineSize:F2} 字节");

			// 3. 计算抽样参数
			long totalLines = (long)(inputInfo.Length / avgLineSize);
			long targetLines = Math.Max(1, (long)(MaxSizeBytes / avgLineSize));
			long interval = Math.Max(1, totalLines / targetLines);

			Console.WriteLine($"估算总行数: {totalLines:N0}");
			Console.WriteLine($"目标行数: {targetLines:N0}");
			Console.WriteLine($"抽样间隔: 每 {interval} 行抽取 1 行");
			Console.WriteLine($"预期输出大小: ~{(targetLines * avgLineSize) / 1024 / 1024} MB");
			Console.WriteLine("开始处理...\n");

			// 4. 执行抽取
			long extractedCount = ExtractLines(inputFile, outputFile, interval, hasHeader);

			// 5. 验证结果
			var outputInfo = new FileInfo(outputFile);
			Console.WriteLine($"\n完成！");
			Console.WriteLine($"抽取行数: {extractedCount:N0}");
			Console.WriteLine($"实际输出大小: {outputInfo.Length / 1024.0 / 1024.0:F2} MB ({outputInfo.Length:N0} 字节)");

			if (outputInfo.Length > MaxSizeBytes * 1.1) // 允许10%超调
			{
				Console.WriteLine("警告：输出文件略大于15MB，如需严格限制请手动调整间隔参数");
			}

			return 0;
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine($"\n处理过程中发生错误: {ex.Message}");
			Console.Error.WriteLine(ex.StackTrace);
			return 2;
		}
	}

	/// <summary>
	/// 通过读取原始字节流估算平均行大小（避免编码转换误差）
	/// </summary>
	static double EstimateAverageLineSize(string filePath, int sampleLines)
	{
		long totalBytes = 0;
		int linesRead = 0;

		using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
		using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
		{
			while (linesRead < sampleLines)
			{
				long posBefore = stream.Position;
				string line = reader.ReadLine();

				if (line == null) break;

				long posAfter = stream.Position;
				totalBytes += (posAfter - posBefore); // 实际读取的字节数
				linesRead++;
			}
		}

		return linesRead == 0 ? 1.0 : (double)totalBytes / linesRead;
	}

	/// <summary>
	/// 按间隔抽取行，严格控制输出大小
	/// </summary>
	static long ExtractLines(string inputPath, string outputPath, long interval, bool hasHeader)
	{
		long lineCount = 0;
		long extractedCount = 0;
		long currentSize = 0;
		DateTime startTime = DateTime.Now;

		using (var inputStream = new FileStream(inputPath, FileMode.Open, FileAccess.Read))
		using (var reader = new StreamReader(inputStream, Encoding.UTF8))
		using (var writer = new StreamWriter(outputPath, false, Encoding.UTF8))
		{
			// 处理标题行
			if (hasHeader)
			{
				string header = reader.ReadLine();
				if (header != null)
				{
					writer.WriteLine(header);
					// 估算标题行大小（实际写入的字节数）
					currentSize = Encoding.UTF8.GetByteCount(header) + 2; // +2 for \r\n
					lineCount++;
				}
			}

			string line;
			while ((line = reader.ReadLine()) != null)
			{
				lineCount++;

				// 按间隔抽样
				if ((lineCount - 1) % interval == 0) // 减1因为标题行已处理
				{
					writer.WriteLine(line);
					extractedCount++;

					// 累计大小（使用与写入相同的编码计算）
					currentSize += Encoding.UTF8.GetByteCount(line) + 2;

					// 严格大小检查：达到目标大小时停止
					if (currentSize >= MaxSizeBytes)
					{
						Console.WriteLine($"\n已达到目标大小限制 ({MaxSizeBytes / 1024 / 1024} MB)，停止抽取");
						break;
					}
				}

				// 进度报告
				if (lineCount % ProgressReportInterval == 0)
				{
					ReportProgress(inputStream.Position, inputStream.Length, extractedCount, startTime);
				}
			}
		}

		return extractedCount;
	}

	static void ReportProgress(long currentBytes, long totalBytes, long extractedLines, DateTime startTime)
	{
		double percent = (double)currentBytes / totalBytes * 100;
		TimeSpan elapsed = DateTime.Now - startTime;
		double mbPerSec = (currentBytes / 1024.0 / 1024.0) / elapsed.TotalSeconds;
		double estimatedRemainingSec = (totalBytes - currentBytes) / (currentBytes / elapsed.TotalSeconds);

		Console.WriteLine($"进度: {percent:F1}% | 已处理: {currentBytes / 1024 / 1024} MB | " +
						 $"已抽取: {extractedLines:N0} 行 | " +
						 $"速度: {mbPerSec:F1} MB/s | " +
						 $"剩余时间: {TimeSpan.FromSeconds(estimatedRemainingSec):hh\\:mm\\:ss}");
	}
}