using Microsoft.AspNetCore.Mvc;
using TodoApi.Data;
using TodoApi.Models;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;

namespace TodoApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ParallelDemoController : ControllerBase
{
    private readonly TodoContext _context;
    private readonly ILogger<ParallelDemoController> _logger;

    public ParallelDemoController(TodoContext context, ILogger<ParallelDemoController> logger)
    {
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// Demo: Process items in parallel using Parallel.ForEach
    /// </summary>
    [HttpGet("parallel-foreach")]
    public async Task<ActionResult> ParallelForEachDemo()
    {
        var todos = await _context.TodoItems.Take(10).ToListAsync();
        var results = new List<string>();
        var lockObject = new object();

        var sw = Stopwatch.StartNew();

        // Process items in parallel
        Parallel.ForEach(todos, todo =>
        {
            // Simulate some CPU-intensive work
            Thread.Sleep(100);

            var result = $"Processed: {todo.Title} on Thread {Environment.CurrentManagedThreadId}";

            // Thread-safe addition to results
            lock (lockObject)
            {
                results.Add(result);
            }
        });

        sw.Stop();

        return Ok(new
        {
            message = "Parallel.ForEach completed",
            itemsProcessed = todos.Count,
            elapsedMs = sw.ElapsedMilliseconds,
            results
        });
    }

    /// <summary>
    /// Demo: Run multiple tasks concurrently with Task.WhenAll
    /// </summary>
    [HttpGet("task-whenall")]
    public async Task<ActionResult> TaskWhenAllDemo()
    {
        var sw = Stopwatch.StartNew();

        // Start multiple independent tasks
        var task1 = GetTodoCountAsync();
        var task2 = GetCompletedCountAsync();
        var task3 = GetActiveCountAsync();
        var task4 = GetRecentTodosAsync();

        // Wait for all tasks to complete
        await Task.WhenAll(task1, task2, task3, task4);

        sw.Stop();

        return Ok(new
        {
            message = "Task.WhenAll completed",
            totalTodos = task1.Result,
            completedTodos = task2.Result,
            activeTodos = task3.Result,
            recentTodos = task4.Result.Count,
            elapsedMs = sw.ElapsedMilliseconds
        });
    }

    /// <summary>
    /// Demo: Run multiple tasks and return first completed with Task.WhenAny
    /// </summary>
    [HttpGet("task-whenany")]
    public async Task<ActionResult> TaskWhenAnyDemo()
    {
        var sw = Stopwatch.StartNew();

        // Create tasks with different delays
        var task1 = SimulateSlowOperationAsync("Database", 1000);
        var task2 = SimulateSlowOperationAsync("Cache", 500);
        var task3 = SimulateSlowOperationAsync("API", 2000);

        // Wait for first task to complete
        var completedTask = await Task.WhenAny(task1, task2, task3);
        var result = await completedTask;

        sw.Stop();

        return Ok(new
        {
            message = "Task.WhenAny completed",
            winner = result,
            elapsedMs = sw.ElapsedMilliseconds,
            note = "Returned as soon as fastest task completed"
        });
    }

    /// <summary>
    /// Demo: Process items in batches with controlled parallelism
    /// </summary>
    [HttpGet("parallel-batch")]
    public async Task<ActionResult> ParallelBatchDemo()
    {
        var todos = await _context.TodoItems.Take(20).ToListAsync();
        var results = new List<string>();
        var lockObject = new object();
        var sw = Stopwatch.StartNew();

        // Process with max 3 parallel tasks at a time
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = 3
        };

        Parallel.ForEach(todos, parallelOptions, todo =>
        {
            Thread.Sleep(200); // Simulate work

            lock (lockObject)
            {
                results.Add($"{todo.Title} - Thread: {Environment.CurrentManagedThreadId}");
            }
        });

        sw.Stop();

        return Ok(new
        {
            message = "Parallel batch processing completed",
            maxParallelism = 3,
            itemsProcessed = todos.Count,
            elapsedMs = sw.ElapsedMilliseconds,
            results
        });
    }

    /// <summary>
    /// Demo: PLINQ (Parallel LINQ) for parallel queries
    /// </summary>
    [HttpGet("plinq")]
    public async Task<ActionResult> PLinqDemo()
    {
        var todos = await _context.TodoItems.ToListAsync();
        var sw = Stopwatch.StartNew();

        // Process with PLINQ
        var results = todos
            .AsParallel()
            .WithDegreeOfParallelism(4)
            .Where(t => t.Title.Length > 3)
            .Select(t => new
            {
                t.Id,
                t.Title,
                ThreadId = Environment.CurrentManagedThreadId,
                TitleLength = t.Title.Length
            })
            .ToList();

        sw.Stop();

        return Ok(new
        {
            message = "PLINQ query completed",
            itemsProcessed = todos.Count,
            resultsCount = results.Count,
            elapsedMs = sw.ElapsedMilliseconds,
            results = results.Take(10)
        });
    }

    /// <summary>
    /// Demo: Async parallel processing with SemaphoreSlim for throttling
    /// </summary>
    [HttpGet("semaphore-throttle")]
    public async Task<ActionResult> SemaphoreThrottleDemo()
    {
        var todos = await _context.TodoItems.Take(10).ToListAsync();
        var sw = Stopwatch.StartNew();

        // Allow max 3 concurrent operations
        using var semaphore = new SemaphoreSlim(3);
        var tasks = new List<Task<string>>();

        foreach (var todo in todos)
        {
            tasks.Add(ProcessWithThrottleAsync(todo, semaphore));
        }

        var results = await Task.WhenAll(tasks);
        sw.Stop();

        return Ok(new
        {
            message = "Throttled async processing completed",
            maxConcurrency = 3,
            itemsProcessed = todos.Count,
            elapsedMs = sw.ElapsedMilliseconds,
            results
        });
    }

    /// <summary>
    /// Demo: Fire and forget task (not recommended for critical operations)
    /// </summary>
    [HttpPost("fire-and-forget")]
    public ActionResult FireAndForgetDemo()
    {
        // Start task without awaiting
        _ = Task.Run(async () =>
        {
            await Task.Delay(5000);
            _logger.LogInformation("Fire and forget task completed after 5 seconds");
        });

        return Ok(new
        {
            message = "Task started in background",
            note = "Response returned immediately. Task continues running."
        });
    }

    /// <summary>
    /// Demo: Compare sequential vs parallel performance
    /// </summary>
    [HttpGet("compare-performance")]
    public async Task<ActionResult> ComparePerformanceDemo()
    {
        var todos = await _context.TodoItems.Take(20).ToListAsync();

        // Sequential processing
        var sw1 = Stopwatch.StartNew();
        var sequentialResults = new List<int>();
        foreach (var todo in todos)
        {
            Thread.Sleep(50); // Simulate work
            sequentialResults.Add(todo.Title.Length);
        }
        sw1.Stop();

        // Parallel processing
        var sw2 = Stopwatch.StartNew();
        var parallelResults = new List<int>();
        var lockObj = new object();
        Parallel.ForEach(todos, todo =>
        {
            Thread.Sleep(50); // Simulate work
            lock (lockObj)
            {
                parallelResults.Add(todo.Title.Length);
            }
        });
        sw2.Stop();

        return Ok(new
        {
            itemsProcessed = todos.Count,
            sequential = new
            {
                elapsedMs = sw1.ElapsedMilliseconds,
                results = sequentialResults.Take(5)
            },
            parallel = new
            {
                elapsedMs = sw2.ElapsedMilliseconds,
                results = parallelResults.Take(5)
            },
            speedup = $"{sw1.ElapsedMilliseconds / (double)sw2.ElapsedMilliseconds:F2}x faster"
        });
    }

    #region Helper Methods

    private async Task<int> GetTodoCountAsync()
    {
        await Task.Delay(100); // Simulate delay
        return await _context.TodoItems.CountAsync();
    }

    private async Task<int> GetCompletedCountAsync()
    {
        await Task.Delay(150); // Simulate delay
        return await _context.TodoItems.CountAsync(t => t.IsCompleted);
    }

    private async Task<int> GetActiveCountAsync()
    {
        await Task.Delay(120); // Simulate delay
        return await _context.TodoItems.CountAsync(t => !t.IsCompleted);
    }

    private async Task<List<TodoItem>> GetRecentTodosAsync()
    {
        await Task.Delay(200); // Simulate delay
        var weekAgo = DateTime.UtcNow.AddDays(-7);
        return await _context.TodoItems
            .Where(t => t.CreatedAt > weekAgo)
            .ToListAsync();
    }

    private async Task<string> SimulateSlowOperationAsync(string source, int delayMs)
    {
        await Task.Delay(delayMs);
        return $"{source} (took {delayMs}ms)";
    }

    private async Task<string> ProcessWithThrottleAsync(TodoItem todo, SemaphoreSlim semaphore)
    {
        await semaphore.WaitAsync();
        try
        {
            await Task.Delay(500); // Simulate async work
            return $"Processed: {todo.Title}";
        }
        finally
        {
            semaphore.Release();
        }
    }

    #endregion
}
