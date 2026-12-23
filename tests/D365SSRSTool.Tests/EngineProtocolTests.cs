using System.IO.Pipes;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Preview;

namespace D365SSRSTool.Tests;

/// <summary>The app's side of the engine protocol: the wire format, and the connection over real pipes.</summary>
public sealed class EngineProtocolTests
{
    [Fact]
    public void A_message_is_one_line_and_reads_back_the_same()
    {
        var request = new EngineRequest
        {
            Id = 7,
            Command = EngineRequest.PreviewCommand,
            Preview = new PreviewRequest { Report = "Invoice", Design = "Report", Rows = 5, Parameters = { new NameValue("Note", "two\r\nlines \"quoted\"") } },
        };

        string line = EngineProtocol.ToLine(request);
        EngineRequest back = EngineProtocol.FromLine<EngineRequest>(line);

        Assert.DoesNotContain('\n', line);
        Assert.Equal(7, back.Id);
        Assert.Equal("Invoice", back.Preview.Report);
        Assert.Equal(5, back.Preview.Rows);
        Assert.Equal(192, back.Preview.Dpi);
        Assert.Equal("two\r\nlines \"quoted\"", Assert.Single(back.Preview.Parameters).Value);
    }

    [Fact]
    public void Dataset_rows_travel_with_nulls_and_nested_lists()
    {
        var request = new EngineRequest { Id = 3, Command = EngineRequest.PreviewCommand, Preview = new PreviewRequest { Report = "R" } };
        request.Preview.DataSets.Add(new DataSetRows("Lines") { Columns = ["AccountNum", "Amount"], Rows = [["C-0001", "1234.5"], ["C-0002", null!]] });

        EngineRequest back = EngineProtocol.FromLine<EngineRequest>(EngineProtocol.ToLine(request));

        DataSetRows rows = Assert.Single(back.Preview.DataSets);
        Assert.Equal(["AccountNum", "Amount"], rows.Columns);
        Assert.Equal("1234.5", rows.Rows[0][1]);
        Assert.Null(rows.Rows[1][1]);
    }

    [Fact]
    public void An_edited_design_travels_whole_and_none_reads_as_null()
    {
        const string rdl = "<?xml version=\"1.0\"?>\r\n<Report xmlns=\"x\"><Body><Value>=\"a\" & \"b\"</Value></Body></Report>";
        var request = new EngineRequest { Id = 4, Command = EngineRequest.PreviewCommand, Preview = new PreviewRequest { Report = "R", DesignRdl = rdl } };

        string line = EngineProtocol.ToLine(request);

        Assert.DoesNotContain('\n', line);
        Assert.Equal(rdl, EngineProtocol.FromLine<EngineRequest>(line).Preview.DesignRdl);
        Assert.Null(EngineProtocol.FromLine<EngineRequest>("""{"Id":1,"Command":"preview","Preview":{"Report":"R"}}""").Preview.DesignRdl);
    }

    [Fact]
    public void A_deployment_and_its_answer_travel()
    {
        var request = new EngineRequest { Id = 5, Command = EngineRequest.DeployCommand, Deploy = new DeployRequest { Report = "SalesInvoice", ReportFile = @"C:\P\M\AxReport\SalesInvoice.xml" } };
        var answer = new EngineResponse
        {
            Id = 5,
            Kind = EngineResponse.ResultKind,
            Deployment = new DeployResponse { Succeeded = true, Server = "http://127.0.0.1:80/ReportServer", Module = "ApplicationSuite", Designs = ["Report"], Messages = ["Info: deployed"], Milliseconds = 19_000 },
        };

        DeployRequest read = EngineProtocol.FromLine<EngineRequest>(EngineProtocol.ToLine(request)).Deploy;
        DeployResponse back = EngineProtocol.FromLine<EngineResponse>(EngineProtocol.ToLine(answer)).Deployment;

        Assert.Equal(("SalesInvoice", @"C:\P\M\AxReport\SalesInvoice.xml"), (read.Report, read.ReportFile));
        Assert.Equal((true, "http://127.0.0.1:80/ReportServer", "ApplicationSuite", "Report", "Info: deployed", 19_000L),
                     (back.Succeeded, back.Server, back.Module, back.Designs.Single(), back.Messages.Single(), back.Milliseconds));
        Assert.Null(EngineProtocol.FromLine<EngineRequest>("""{"Id":1,"Command":"deploy","Deploy":{"Report":"R"}}""").Deploy.ReportFile);
    }

    [Fact]
    public void A_restore_and_its_changes_travel()
    {
        var request = new EngineRequest
        {
            Id = 6, Command = EngineRequest.RestoreCommand,
            Restore = new RestoreRequest { Report = "SalesInvoice", ReportFile = @"C:\P\M\AxReport\SalesInvoice.xml", DataSets = ["Lines"], Save = true },
        };
        var change = new RestoreChange { Area = RestoreChange.FieldArea, DataSet = "Lines", Name = "Amount", Change = RestoreChange.Added, Details = "System.Decimal" };
        var answer = new EngineResponse
        {
            Id = 6,
            Kind = EngineResponse.ResultKind,
            Restoration = new RestoreResponse { Succeeded = true, Saved = true, DataSets = ["Lines"], Changes = [change], Milliseconds = 5_000 },
        };

        RestoreRequest read = EngineProtocol.FromLine<EngineRequest>(EngineProtocol.ToLine(request)).Restore;
        RestoreResponse back = EngineProtocol.FromLine<EngineResponse>(EngineProtocol.ToLine(answer)).Restoration;

        Assert.Equal(("SalesInvoice", "Lines", true), (read.Report, read.DataSets.Single(), read.Save));
        Assert.Equal((true, true, "Lines", 5_000L), (back.Succeeded, back.Saved, back.DataSets.Single(), back.Milliseconds));
        Assert.Equal(("Field", "Lines", "Amount", "Added", "System.Decimal"),
                     (back.Changes[0].Area, back.Changes[0].DataSet, back.Changes[0].Name, back.Changes[0].Change, back.Changes[0].Details));
        Assert.Null(EngineProtocol.FromLine<EngineRequest>("""{"Id":1,"Command":"restore","Restore":{"Report":"R","ReportFile":"f"}}""").Restore.DataSets);
    }

    [Fact]
    public void A_parameter_change_travels_with_only_what_changed()
    {
        var request = new EngineRequest
        {
            Id = 7, Command = EngineRequest.ParameterCommand,
            Parameter = new ParameterRequest { Report = "SalesInvoice", ReportFile = "f", Parameter = "ShowTotals", Nullable = false, DefaultValue = "", Save = true },
        };

        string line = EngineProtocol.ToLine(request);
        ParameterRequest read = EngineProtocol.FromLine<EngineRequest>(line).Parameter;
        ParameterResponse back = EngineProtocol.FromLine<EngineResponse>(EngineProtocol.ToLine(new EngineResponse
        {
            Id = 7, Kind = EngineResponse.ResultKind,
            ParameterEdit = new ParameterResponse { Succeeded = true, Saved = true, Changes = [new RestoreChange { Name = "ShowTotals", Details = "Nullable: True -> False" }] },
        })).ParameterEdit;

        Assert.Equal(("ShowTotals", (bool?)false, "", (string?)null, (bool?)null, true),
                     (read.Parameter, read.Nullable, read.DefaultValue, read.PromptString, read.AllowBlank, read.Save));
        Assert.DoesNotContain("PromptString", line);                             // kept: not sent
        Assert.Equal((true, "Nullable: True -> False"), (back.Saved, back.Changes.Single().Details));
    }

    [Fact]
    public void A_hand_written_request_reads()
    {
        const string line = """{"Id":1,"Command":"preview","Preview":{"Report":"R","Design":"Report","Rows":2,"DataSets":[{"Name":"Lines","Columns":["A","B"],"Rows":[["x","1"],["y",null]]},{"Name":"Elsewhere","Columns":[],"Rows":[]}]}}""";

        EngineRequest request = EngineProtocol.FromLine<EngineRequest>(line);

        Assert.Equal(2, request.Preview.DataSets.Count);
    }

    /// <summary>A pretend engine on the other end of two pipes.</summary>
    private sealed class PipeEngine : IDisposable
    {
        private readonly AnonymousPipeServerStream _toEngine = new(PipeDirection.Out);
        private readonly AnonymousPipeServerStream _fromEngine = new(PipeDirection.In);
        private readonly AnonymousPipeClientStream _engineIn;
        private readonly AnonymousPipeClientStream _engineOut;

        public PipeEngine()
        {
            _engineIn = new AnonymousPipeClientStream(PipeDirection.In, _toEngine.ClientSafePipeHandle);
            _engineOut = new AnonymousPipeClientStream(PipeDirection.Out, _fromEngine.ClientSafePipeHandle);
            AppInput = new StreamWriter(_toEngine, EngineProtocol.Encoding) { AutoFlush = true };
            AppOutput = new StreamReader(_fromEngine, EngineProtocol.Encoding);
            Requests = new StreamReader(_engineIn, EngineProtocol.Encoding);
            Answers = new StreamWriter(_engineOut, EngineProtocol.Encoding) { AutoFlush = true };
        }

        public StreamWriter AppInput { get; }
        public StreamReader AppOutput { get; }
        public StreamReader Requests { get; }
        public StreamWriter Answers { get; }

        public void Send(EngineResponse response) => Answers.WriteLine(EngineProtocol.ToLine(response));

        public async Task<EngineRequest> ReceiveAsync() => EngineProtocol.FromLine<EngineRequest>((await Requests.ReadLineAsync())!);

        /// <summary>The engine ends: its output closes.</summary>
        public void Exit() => Answers.Dispose();

        public void Dispose()
        {
            foreach (IDisposable d in new IDisposable[] { Answers, Requests, AppInput, AppOutput, _engineIn, _engineOut, _toEngine, _fromEngine })
            {
                try { d.Dispose(); } catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Answers_are_matched_to_their_requests_once_the_engine_is_ready()
    {
        using var engine = new PipeEngine();
        var connection = new EngineConnection(engine.AppInput, engine.AppOutput);

        engine.Answers.WriteLine("not a message");                       // ignored
        engine.Send(new EngineResponse { Kind = EngineResponse.ReadyKind, Message = "Packages X" });
        Assert.Equal("Packages X", await connection.Ready.WaitAsync(TimeSpan.FromSeconds(10)));

        Task<EngineResponse> first = connection.SendAsync(new EngineRequest { Command = EngineRequest.PreviewCommand });
        Task<EngineResponse> second = connection.SendAsync(new EngineRequest { Command = EngineRequest.PreviewCommand });
        EngineRequest a = await engine.ReceiveAsync(), b = await engine.ReceiveAsync();

        // Answered in the other order: each still reaches its own request.
        engine.Send(new EngineResponse { Id = b.Id, Kind = EngineResponse.ErrorKind, Message = "second" });
        engine.Send(new EngineResponse { Id = a.Id, Kind = EngineResponse.ResultKind, Preview = new PreviewResponse { PageCount = 2 } });

        Assert.Equal(2, (await first.WaitAsync(TimeSpan.FromSeconds(10))).Preview.PageCount);
        Assert.Equal("second", (await second.WaitAsync(TimeSpan.FromSeconds(10))).Message);
        Assert.NotEqual(a.Id, b.Id);
    }

    /// <summary>Collects what it is told, at once (Progress&lt;T&gt; would post it).</summary>
    private sealed class StepList : IProgress<string>
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Steps { get; } = new();

        public void Report(string value) => Steps.Enqueue(value);
    }

    [Fact]
    public async Task Progress_messages_reach_their_own_request_before_its_answer()
    {
        using var engine = new PipeEngine();
        var connection = new EngineConnection(engine.AppInput, engine.AppOutput);
        engine.Send(new EngineResponse { Kind = EngineResponse.ReadyKind });
        await connection.Ready.WaitAsync(TimeSpan.FromSeconds(10));

        StepList firstSteps = new(), secondSteps = new();
        Task<EngineResponse> first = connection.SendAsync(new EngineRequest { Command = EngineRequest.PreviewCommand }, firstSteps);
        Task<EngineResponse> second = connection.SendAsync(new EngineRequest { Command = EngineRequest.PreviewCommand }, secondSteps);
        EngineRequest a = await engine.ReceiveAsync(), b = await engine.ReceiveAsync();

        engine.Send(new EngineResponse { Id = a.Id, Kind = EngineResponse.ProgressKind, Message = "Opening the F&O metadata..." });
        engine.Send(new EngineResponse { Id = a.Id, Kind = EngineResponse.ProgressKind, Message = "Rendering the pages..." });
        engine.Send(new EngineResponse { Id = a.Id, Kind = EngineResponse.ResultKind, Preview = new PreviewResponse { PageCount = 1 } });
        engine.Send(new EngineResponse { Id = a.Id, Kind = EngineResponse.ProgressKind, Message = "late" });        // answered: dropped
        engine.Send(new EngineResponse { Id = b.Id, Kind = EngineResponse.ResultKind, Preview = new PreviewResponse { PageCount = 2 } });

        Assert.Equal(1, (await first.WaitAsync(TimeSpan.FromSeconds(10))).Preview.PageCount);   // a progress message is no answer
        Assert.Equal(2, (await second.WaitAsync(TimeSpan.FromSeconds(10))).Preview.PageCount);
        Assert.Equal(["Opening the F&O metadata...", "Rendering the pages..."], firstSteps.Steps);
        Assert.Empty(secondSteps.Steps);
    }

    [Fact]
    public async Task When_the_engine_stops_what_waits_fails_with_its_last_words()
    {
        using var engine = new PipeEngine();
        var connection = new EngineConnection(engine.AppInput, engine.AppOutput, () => "FileNotFoundException: Microsoft.Dynamics.AX.Metadata");
        engine.Send(new EngineResponse { Kind = EngineResponse.ReadyKind });
        await connection.Ready.WaitAsync(TimeSpan.FromSeconds(10));

        Task<EngineResponse> pending = connection.SendAsync(new EngineRequest { Command = EngineRequest.PreviewCommand });
        await engine.ReceiveAsync();
        engine.Exit();

        var error = await Assert.ThrowsAsync<EngineException>(() => pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("The engine stopped", error.Message);
        Assert.Contains("FileNotFoundException", error.Message);
        await connection.Reading.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(connection.IsClosed);
        await Assert.ThrowsAsync<EngineException>(() => connection.SendAsync(new EngineRequest { Command = EngineRequest.PreviewCommand }));
    }

    [Fact]
    public async Task An_engine_that_stops_before_it_is_ready_fails_the_wait()
    {
        using var engine = new PipeEngine();
        var connection = new EngineConnection(engine.AppInput, engine.AppOutput, () => "No PackagesLocalDirectory found");
        engine.Exit();

        var error = await Assert.ThrowsAsync<EngineException>(() => connection.Ready.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("No PackagesLocalDirectory found", error.Message);
    }

    [Fact]
    public void The_engine_is_found_where_it_is_set_published_or_built()
    {
        string root = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            string app = Path.Combine(root, "src", "D365SSRSTool", "bin", "Debug", "net10.0-windows");
            string built = Path.Combine(root, "src", "D365SSRSTool.Engine", "bin", "Release", "net48", EngineLocator.FileName);
            string published = Path.Combine(app, "engine", EngineLocator.FileName);
            Directory.CreateDirectory(app);
            Directory.CreateDirectory(Path.GetDirectoryName(built)!);
            File.WriteAllText(built, string.Empty);
            string? none(string _) => null;

            Assert.Equal(built, EngineLocator.Find(app, none));

            Directory.CreateDirectory(Path.GetDirectoryName(published)!);
            File.WriteAllText(published, string.Empty);
            Assert.Equal(published, EngineLocator.Find(app, none));

            Assert.Equal(built, EngineLocator.Find(app, name => name == EngineLocator.Variable ? built : null));
            Assert.Null(EngineLocator.Find(app, name => name == EngineLocator.Variable ? Path.Combine(root, "missing.exe") : null));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
