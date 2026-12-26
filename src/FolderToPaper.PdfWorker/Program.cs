using System.Text;
using System.Text.Json;
using FolderToPaper.Core;
using FolderToPaper.Pdf;

// FolderToPaper.PdfWorker: one JSON request per line on standard input ({"path":"..."}), one JSON answer per line on
// standard output ({"problem":"None","pages":3,"sizes":[210,297,...]}). Files are only read, never changed. The parent
// (IsolatedPdfInspector) gives each file a time limit and ends this process if it takes too long or crashes.
// It never writes a log or any file.
Console.InputEncoding = Encoding.UTF8;
var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
var inspector = new PdfiumInspector(log: null, timeLimit: TimeSpan.FromHours(1)); // the parent enforces the real limit

while (await input.ReadLineAsync() is { } line)
{
    WorkerAnswer answer;
    try
    {
        var request = JsonSerializer.Deserialize(line, WorkerJson.Default.WorkerRequest);
        if (request?.Path is not { Length: > 0 } path)
        {
            answer = new WorkerAnswer(nameof(PdfProblem.Damaged), 0, []);
        }
        else
        {
            var info = await inspector.InspectAsync(path);
            answer = new WorkerAnswer(info.Problem.ToString(), info.PageCount,
                info.PageSizes.SelectMany(s => (double[])[s.WidthMm, s.HeightMm]).ToArray());
        }
    }
    catch (Exception)
    {
        answer = new WorkerAnswer(nameof(PdfProblem.Damaged), 0, []);
    }
    output.WriteLine(JsonSerializer.Serialize(answer, WorkerJson.Default.WorkerAnswer));
}
return 0;
