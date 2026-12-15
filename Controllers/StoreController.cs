using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Models;
using TodoApi.Services;

namespace TodoApi.Controllers;

/// Schemaless JSON document store for quick prototypes (json-server style).
/// Same routes and response shape as springbackend's /api/store, so either
/// backend can serve the same client. Public, like /api/todo: do not put
/// private data here.
[ApiController]
[Route("api/store")]
public class StoreController : ControllerBase
{
    private readonly TodoContext _db;

    public StoreController(TodoContext db)
    {
        _db = db;
    }

    /// <summary>List collection names.</summary>
    [HttpGet]
    public async Task<ActionResult<List<string>>> ListCollections(CancellationToken ct)
    {
        return await _db.StoreDocuments
            .Select(d => d.Collection)
            .Distinct()
            .OrderBy(c => c)
            .ToListAsync(ct);
    }

    /// <summary>List all documents in a collection, oldest first.</summary>
    [HttpGet("{collection}")]
    public async Task<IActionResult> ListDocuments(string collection, CancellationToken ct)
    {
        if (!StoreDocuments.IsValidCollection(collection))
        {
            return InvalidCollection();
        }

        var docs = await _db.StoreDocuments
            .AsNoTracking()
            .Where(d => d.Collection == collection)
            .OrderBy(d => d.CreatedAt)
            .ToListAsync(ct);
        return Ok(new JsonArray(docs.Select(d => (JsonNode)StoreDocuments.ToResponse(d)).ToArray()));
    }

    /// <summary>Create a document from any JSON object body.</summary>
    [HttpPost("{collection}")]
    public async Task<IActionResult> CreateDocument(
        string collection,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JsonNode? body,
        CancellationToken ct)
    {
        if (!StoreDocuments.IsValidCollection(collection))
        {
            return InvalidCollection();
        }
        var data = StoreDocuments.Sanitize(body);
        if (data == null)
        {
            return NotAnObject();
        }

        var now = DateTime.UtcNow;
        var doc = new StoreDocument
        {
            Collection = collection,
            Data = data.ToJsonString(),
            CreatedAt = now,
            UpdatedAt = now,
        };
        _db.StoreDocuments.Add(doc);
        await _db.SaveChangesAsync(ct);

        return CreatedAtAction(
            nameof(GetDocument),
            new { collection, id = doc.Id },
            StoreDocuments.ToResponse(doc));
    }

    /// <summary>Get one document.</summary>
    [HttpGet("{collection}/{id:guid}")]
    public async Task<IActionResult> GetDocument(string collection, Guid id, CancellationToken ct)
    {
        if (!StoreDocuments.IsValidCollection(collection))
        {
            return InvalidCollection();
        }
        var doc = await Find(collection, id, ct);
        return doc == null ? DocumentNotFound(collection, id) : Ok(StoreDocuments.ToResponse(doc));
    }

    /// <summary>Replace a document's whole body.</summary>
    [HttpPut("{collection}/{id:guid}")]
    public Task<IActionResult> ReplaceDocument(
        string collection,
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JsonNode? body,
        CancellationToken ct) =>
        Update(collection, id, body, merge: false, ct);

    /// <summary>Merge top-level keys into a document.</summary>
    [HttpPatch("{collection}/{id:guid}")]
    public Task<IActionResult> PatchDocument(
        string collection,
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JsonNode? body,
        CancellationToken ct) =>
        Update(collection, id, body, merge: true, ct);

    /// <summary>Delete one document.</summary>
    [HttpDelete("{collection}/{id:guid}")]
    public async Task<IActionResult> DeleteDocument(string collection, Guid id, CancellationToken ct)
    {
        if (!StoreDocuments.IsValidCollection(collection))
        {
            return InvalidCollection();
        }
        var deleted = await _db.StoreDocuments
            .Where(d => d.Collection == collection && d.Id == id)
            .ExecuteDeleteAsync(ct);
        return deleted == 0 ? DocumentNotFound(collection, id) : NoContent();
    }

    /// <summary>Delete a whole collection.</summary>
    [HttpDelete("{collection}")]
    public async Task<IActionResult> DeleteCollection(string collection, CancellationToken ct)
    {
        if (!StoreDocuments.IsValidCollection(collection))
        {
            return InvalidCollection();
        }
        await _db.StoreDocuments.Where(d => d.Collection == collection).ExecuteDeleteAsync(ct);
        return NoContent();
    }

    private async Task<IActionResult> Update(
        string collection, Guid id, JsonNode? body, bool merge, CancellationToken ct)
    {
        if (!StoreDocuments.IsValidCollection(collection))
        {
            return InvalidCollection();
        }
        var data = StoreDocuments.Sanitize(body);
        if (data == null)
        {
            return NotAnObject();
        }
        var doc = await Find(collection, id, ct);
        if (doc == null)
        {
            return DocumentNotFound(collection, id);
        }

        var next = merge ? StoreDocuments.Merge(StoreDocuments.ParseData(doc.Data), data) : data;
        doc.Data = next.ToJsonString();
        doc.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(StoreDocuments.ToResponse(doc));
    }

    private Task<StoreDocument?> Find(string collection, Guid id, CancellationToken ct) =>
        _db.StoreDocuments.FirstOrDefaultAsync(d => d.Collection == collection && d.Id == id, ct);

    private BadRequestObjectResult InvalidCollection() =>
        BadRequest(new { error = StoreDocuments.InvalidCollectionMessage });

    private BadRequestObjectResult NotAnObject() =>
        BadRequest(new { error = "Body must be a JSON object" });

    private NotFoundObjectResult DocumentNotFound(string collection, Guid id) =>
        NotFound(new { error = $"Document not found: {collection}/{id}" });
}
