using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Core.Catalog;

/// <summary>
/// The catalog: kits and their files per library root, with a full-text index over titles, creators, tags,
/// descriptions and part names. Paths are stored relative to the root with "/" and their case kept.
/// A scan replaces what it found, keeping row ids stable; what the user edits lives in columns of its own that
/// a scan never writes. Thread-safe: all access goes through one connection guarded by a lock.
/// </summary>
public sealed partial class CatalogDatabase : IDisposable
{
    private const int SchemaVersion = 9;
    private const string DateFormat = "yyyy-MM-dd";
    private const string MeshKinds = "('BinaryStl', 'AsciiStl', 'Obj', 'ThreeMf')";

    /// <summary>
    /// Every tag of every kit as (kit_id, kind, name), kinds and fixed names as in <see cref="TagKind"/> and
    /// <see cref="KitTags"/>. A common table expression, so filters and counts read tags the same way.
    /// </summary>
    private static readonly string s_tagRows = $"""
        tag_rows (kit_id, kind, name) AS (
            SELECT k.id, 'Status', CASE WHEN e.content_key IS NULL THEN 'NotDescribed' ELSE 'Described' END
            FROM kits k LEFT JOIN kit_enrichments e ON e.content_key = k.content_key
            WHERE k.content_key IS NOT NULL
            UNION ALL
            SELECT k.id, 'Status', 'Outdated' FROM kits k JOIN kit_enrichments e ON e.content_key = k.content_key
            WHERE e.prompt_version < {EnrichmentPrompt.Version}
            UNION ALL
            SELECT k.id, 'Status', 'Queued' FROM kits k JOIN enrichment_queue q ON q.content_key = k.content_key
            UNION ALL
            SELECT k.id, 'Faction', a.faction FROM kits k JOIN kit_answers a ON a.content_key = k.content_key WHERE a.faction <> ''
            UNION ALL
            SELECT k.id, 'UnitType', a.unit_type FROM kits k JOIN kit_answers a ON a.content_key = k.content_key WHERE a.unit_type <> ''
            UNION ALL
            SELECT k.id, 'AiTag', t.tag FROM kits k JOIN kit_answer_tags t ON t.content_key = k.content_key
            UNION ALL
            SELECT DISTINCT t.kit_id, 'UserTag', t.tag FROM kit_tags t
            UNION ALL
            SELECT DISTINCT f.kit_id, 'FileType', CASE f.kind WHEN 'Obj' THEN 'Obj' WHEN 'ThreeMf' THEN 'ThreeMf' ELSE 'Stl' END
            FROM files f WHERE f.kind IN {MeshKinds}
            UNION ALL
            SELECT DISTINCT f.kit_id, 'Support', CASE WHEN f.support IN ('Supported', 'Presupported') THEN 'Supported' ELSE 'Unsupported' END
            FROM files f WHERE f.kind IN {MeshKinds}
            UNION ALL
            SELECT DISTINCT f.kit_id, 'Part', f.role FROM files f WHERE f.kind IN {MeshKinds} AND f.role <> 'Unknown'
            UNION ALL
            SELECT k.id, 'Creator', k.creator FROM kits k WHERE k.creator IS NOT NULL
            UNION ALL
            SELECT k.id, 'Source', k.site FROM kits k WHERE k.site IS NOT NULL
        )
        """;

    private readonly SqliteConnection _connection;
    private readonly Lock _lock = new();

    public CatalogDatabase(string path)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            ForeignKeys = true,
        };
        _connection = new SqliteConnection(connectionString.ToString());
        _connection.Open();
        try
        {
            Execute("PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;");
            Migrate();
        }
        catch (Exception e) when (e is NotSupportedException or SqliteException)
        {
            // Nobody can dispose a catalog whose constructor failed, so the file must be let go here.
            _connection.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _connection.Dispose();
    }

    /// <summary>
    /// Stores the result of scanning <paramref name="rootPath"/>: kits and files found are added or updated,
    /// those no longer found are removed, except below <paramref name="unreadableFolders"/>, which the scan could
    /// not look into. Kits of other roots stay as they are.
    /// </summary>
    public void SaveScan(string rootPath, IReadOnlyList<Kit> kits, DateTimeOffset scannedAt, IReadOnlyList<string>? unreadableFolders = null)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            (long rootId, long generation) = BeginRootScan(rootPath, scannedAt);
            foreach (Kit kit in kits)
            {
                long kitId = UpsertKit(rootId, generation, kit, scannedAt);
                foreach (KitFile file in kit.Files)
                {
                    UpsertFile(rootId, kitId, generation, file);
                }
            }

            RemoveUnseen(rootId, generation, unreadableFolders ?? []);
            IndexKits("k.root_id = $root", ("$root", rootId));
            transaction.Commit();
        }
    }

    /// <summary>What the last scan of <paramref name="rootPath"/> learned about each file, by relative path.</summary>
    public IReadOnlyDictionary<string, LibraryFile> GetKnownFiles(string rootPath)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT f.path, f.size, f.mtime, f.kind, f.triangles, f.fingerprint
                FROM files f JOIN roots r ON r.id = f.root_id
                WHERE r.path_key = $key
                """;
            command.Parameters.AddWithValue("$key", RootKey(rootPath));

            Dictionary<string, LibraryFile> files = new(StringComparer.Ordinal);
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                var file = new LibraryFile(
                    RelativePath: reader.GetString(0),
                    Size: reader.GetInt64(1),
                    ModifiedUtc: new DateTime(reader.GetInt64(2), DateTimeKind.Utc),
                    Kind: Enum.Parse<FileKind>(reader.GetString(3)),
                    TriangleCount: reader.IsDBNull(4) ? null : reader.GetInt64(4),
                    Fingerprint: reader.GetString(5));
                files[file.RelativePath] = file;
            }

            return files;
        }
    }

    /// <summary>
    /// Kits matching every word of <paramref name="text"/>, each word also matching longer words it starts
    /// ("blood" finds "Brass Behemoth"), best match first. Without text: every kit, by title.
    /// </summary>
    public IReadOnlyList<KitSummary> Search(string? text)
    {
        return Search(new KitQuery(text));
    }

    /// <summary>Kits matching the search text (as in <see cref="Search(string?)"/>) and every filter.</summary>
    public IReadOnlyList<KitSummary> Search(KitQuery query)
    {
        string? match = ToMatchExpression(query.Text);
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();

            // Cover: a picture of the whole kit before one of a part, the bigger file the bigger picture. For a
            // render, the largest part, unsupported first, since supports hide the model.
            StringBuilder sql = new($"""
                WITH {s_tagRows}
                SELECT k.id, ifnull(k.user_title, k.title) AS shown_title, k.collection, k.creator, k.site,
                       (SELECT count(*) FROM files f WHERE f.kit_id = k.id AND f.kind IN {MeshKinds}) AS part_count,
                       (SELECT r.path FROM roots r WHERE r.id = k.root_id),
                       (SELECT f.path FROM files f
                        WHERE f.kit_id = k.id AND f.kind = 'Image' AND f.is_best_picture = 1
                        ORDER BY f.picture_of IS NULL DESC, f.size DESC, f.path LIMIT 1),
                       (SELECT f.fingerprint FROM files f
                        WHERE f.kit_id = k.id AND f.kind IN {MeshKinds}
                        ORDER BY f.support IN ('Supported', 'Presupported'), f.size DESC, f.path LIMIT 1),
                       (SELECT nullif(a.faction, '') FROM kit_answers a WHERE a.content_key = k.content_key) AS faction,
                       (SELECT nullif(a.unit_type, '') FROM kit_answers a WHERE a.content_key = k.content_key) AS unit_type,
                       EXISTS (SELECT 1 FROM kit_enrichments e WHERE e.content_key = k.content_key) AS described,
                       (SELECT group_concat(tag, char(10)) FROM
                           (SELECT DISTINCT t.tag FROM kit_tags t WHERE t.kit_id = k.id ORDER BY t.tag COLLATE NOCASE)),
                       (SELECT group_concat(tag, char(10)) FROM
                           (SELECT t.tag FROM kit_answer_tags t WHERE t.content_key = k.content_key ORDER BY t.tag)),
                       EXISTS (SELECT 1 FROM enrichment_queue q WHERE q.content_key = k.content_key) AS queued
                """);
            AppendKitsMatching(sql, command, query, match);
            sql.Append(OrderBy(query.Sort, query.Descending, isSearching: match is not null));
            command.CommandText = sql.ToString();

            List<KitSummary> kits = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                string? coverPicture = NullableString(reader, 7);
                kits.Add(new KitSummary(
                    Id: reader.GetInt64(0),
                    Title: reader.GetString(1),
                    Collection: reader.GetString(2),
                    Creator: NullableString(reader, 3),
                    Site: NullableString(reader, 4),
                    PartCount: reader.GetInt32(5),
                    CoverPicturePath: coverPicture is null ? null : LibraryLayout.FullPath(reader.GetString(6), coverPicture),
                    CoverFingerprint: NullableString(reader, 8),
                    Faction: NullableString(reader, 9),
                    UnitType: NullableString(reader, 10),
                    IsDescribed: reader.GetBoolean(11),
                    UserTags: Lines(NullableString(reader, 12)),
                    AiTags: Lines(NullableString(reader, 13))));
            }

            return kits;
        }
    }

    /// <summary>
    /// Every tag the kits matching <paramref name="query"/> have, with how many of them have it: by kind, most
    /// used first. Tags no kit in the view has are left out, so choosing one never leads to an empty view. A kind
    /// with active tags is counted as if they were not: its other tags widen the view, and should show.
    /// </summary>
    public IReadOnlyList<TagCount> GetTagCounts(KitQuery query)
    {
        IReadOnlyList<KitTag> active = query.Tags ?? [];
        HashSet<TagKind> activeKinds = [.. active.Select(tag => tag.Kind)];
        List<TagCount> counts = [.. CountTags(query).Where(count => !activeKinds.Contains(count.Kind))];
        foreach (TagKind kind in activeKinds)
        {
            KitQuery withoutKind = query with { Tags = [.. active.Where(tag => tag.Kind != kind)] };
            counts.AddRange(CountTags(withoutKind).Where(count => count.Kind == kind));
        }

        // Stable, so each kind keeps its most-used-first order.
        return [.. counts.OrderBy(count => count.Kind)];
    }

    private List<TagCount> CountTags(KitQuery query)
    {
        string? match = ToMatchExpression(query.Text);
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            StringBuilder sql = new($"""
                WITH {s_tagRows}
                SELECT t.kind, t.name, count(DISTINCT t.kit_id) AS kits FROM tag_rows t
                WHERE t.kit_id IN (SELECT k.id
                """);
            AppendKitsMatching(sql, command, query, match);
            sql.Append(") GROUP BY t.kind, t.name ORDER BY kits DESC, t.name COLLATE NOCASE");
            command.CommandText = sql.ToString();

            List<TagCount> counts = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                counts.Add(new TagCount(Enum.Parse<TagKind>(reader.GetString(0)), reader.GetString(1), reader.GetInt32(2)));
            }

            return counts;
        }
    }

    /// <summary>Puts kits at the end of the AI's queue, or at its start; a kit already in it moves only to the start.</summary>
    public void AddToQueue(IReadOnlyList<long> kitIds, bool first = false)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            IEnumerable<long> inOrder = first ? kitIds.Reverse() : kitIds;
            foreach (long kitId in inOrder)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = first
                    ? """
                      INSERT INTO enrichment_queue (content_key, position)
                      SELECT content_key, ifnull((SELECT min(position) FROM enrichment_queue), 1) - 1
                      FROM kits WHERE id = $kit AND content_key IS NOT NULL
                      ON CONFLICT (content_key) DO UPDATE SET position = excluded.position, problem = NULL
                      """
                    : """
                      INSERT OR IGNORE INTO enrichment_queue (content_key, position)
                      SELECT content_key, ifnull((SELECT max(position) FROM enrichment_queue), 0) + 1
                      FROM kits WHERE id = $kit AND content_key IS NOT NULL
                      """;
                command.Parameters.AddWithValue("$kit", kitId);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    public void RemoveFromQueue(IReadOnlyList<long> kitIds)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            foreach (long kitId in kitIds)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = "DELETE FROM enrichment_queue WHERE content_key = (SELECT content_key FROM kits WHERE id = $kit)";
                command.Parameters.AddWithValue("$kit", kitId);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    /// <summary>
    /// The kits waiting for the AI, first to last. Copies share a place in the queue; the first of them stands for
    /// all. Content no kit has any more is left out until a kit with it turns up again.
    /// </summary>
    public IReadOnlyList<QueueEntry> GetQueue()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT (SELECT min(k.id) FROM kits k WHERE k.content_key = q.content_key) AS kit_id, q.problem
                FROM enrichment_queue q
                WHERE kit_id IS NOT NULL
                ORDER BY q.position
                """;
            List<QueueEntry> entries = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                entries.Add(new QueueEntry(reader.GetInt64(0), NullableString(reader, 1)));
            }

            return entries;
        }
    }

    /// <summary>Each collection (top folder) with how many kits it has, by name; "" holds kits lying at the top.</summary>
    public IReadOnlyList<CollectionCount> GetCollections()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT collection, count(*) FROM kits GROUP BY collection ORDER BY collection COLLATE NOCASE";
            List<CollectionCount> collections = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                collections.Add(new CollectionCount(reader.GetString(0), reader.GetInt32(1)));
            }

            return collections;
        }
    }

    /// <summary>Clears every failure reason, so the queue tries those kits again.</summary>
    public void ClearQueueProblems()
    {
        lock (_lock)
        {
            Execute("UPDATE enrichment_queue SET problem = NULL");
        }
    }

    /// <summary>Takes the kits whose last try failed out of the queue.</summary>
    public void RemoveFailedFromQueue()
    {
        lock (_lock)
        {
            Execute("DELETE FROM enrichment_queue WHERE problem IS NOT NULL");
        }
    }

    /// <summary>Notes why the AI could not describe a queued kit; null clears it for another try.</summary>
    public void SetQueueProblem(long kitId, string? problem)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "UPDATE enrichment_queue SET problem = $problem WHERE content_key = (SELECT content_key FROM kits WHERE id = $kit)";
            command.Parameters.AddWithValue("$kit", kitId);
            command.Parameters.AddWithValue("$problem", TextValue(problem));
            command.ExecuteNonQuery();
        }
    }

    public CatalogKit? GetKit(long id)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT k.id, r.path, k.path, k.collection, k.title, k.user_title, k.is_loose,
                       k.site, k.source_url, k.source_title, k.creator, k.license, k.published_on, k.description,
                       k.downloaded_on, k.first_seen_at
                FROM kits k JOIN roots r ON r.id = k.root_id
                WHERE k.id = $id
                """;
            command.Parameters.AddWithValue("$id", id);

            using SqliteDataReader reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            var source = new SourceInfo(
                Site: NullableString(reader, 7),
                Url: NullableString(reader, 8),
                Title: NullableString(reader, 9),
                Creator: NullableString(reader, 10),
                License: NullableString(reader, 11),
                PublishedOn: NullableDate(reader, 12),
                Description: NullableString(reader, 13));
            return new CatalogKit(
                Id: reader.GetInt64(0),
                RootPath: reader.GetString(1),
                RelativePath: reader.GetString(2),
                Collection: reader.GetString(3),
                Title: reader.GetString(4),
                UserTitle: NullableString(reader, 5),
                IsLooseFile: reader.GetInt64(6) != 0,
                Source: source,
                DownloadedOn: NullableDate(reader, 14),
                FirstSeenAt: new DateTimeOffset(reader.GetInt64(15), TimeSpan.Zero));
        }
    }

    /// <summary>The files of a kit, by path.</summary>
    public IReadOnlyList<CatalogFile> GetFiles(long kitId)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT id, kit_id, path, name, kind, size, triangles, fingerprint, role, support, picture_of, is_best_picture
                FROM files
                WHERE kit_id = $kit
                ORDER BY path
                """;
            command.Parameters.AddWithValue("$kit", kitId);

            List<CatalogFile> files = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                files.Add(new CatalogFile(
                    Id: reader.GetInt64(0),
                    KitId: reader.GetInt64(1),
                    RelativePath: reader.GetString(2),
                    Name: reader.GetString(3),
                    Kind: Enum.Parse<FileKind>(reader.GetString(4)),
                    Size: reader.GetInt64(5),
                    TriangleCount: reader.IsDBNull(6) ? null : reader.GetInt64(6),
                    Fingerprint: reader.GetString(7),
                    Role: Enum.Parse<PartRole>(reader.GetString(8)),
                    Support: Enum.Parse<SupportStatus>(reader.GetString(9)),
                    PictureOf: NullableString(reader, 10),
                    IsBestPicture: reader.GetInt64(11) != 0));
            }

            return files;
        }
    }

    /// <summary>
    /// Meshes whose fingerprint another mesh shares but whose full hash is not known yet, with their full paths.
    /// Only those need reading in full to tell duplicates from look-alikes.
    /// </summary>
    public IReadOnlyList<(long FileId, string Path)> GetFilesNeedingFullHash()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = $"""
                SELECT f.id, r.path, f.path
                FROM files f JOIN roots r ON r.id = f.root_id
                WHERE f.full_hash IS NULL AND f.kind IN {MeshKinds} AND f.fingerprint IN (
                    SELECT fingerprint FROM files WHERE kind IN {MeshKinds} GROUP BY fingerprint HAVING count(*) > 1)
                ORDER BY f.id
                """;

            List<(long, string)> files = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                files.Add((reader.GetInt64(0), LibraryLayout.FullPath(reader.GetString(1), reader.GetString(2))));
            }

            return files;
        }
    }

    public void SetFullHash(long fileId, string fullHash)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "UPDATE files SET full_hash = $hash WHERE id = $id";
            command.Parameters.AddWithValue("$id", fileId);
            command.Parameters.AddWithValue("$hash", fullHash);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Sets of meshes with the same content, largest files first; within a set, by path.</summary>
    public IReadOnlyList<IReadOnlyList<DuplicateFile>> GetDuplicateGroups()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = $"""
                SELECT f.full_hash, f.id, f.kit_id, r.path, f.path, f.size
                FROM files f JOIN roots r ON r.id = f.root_id
                WHERE f.kind IN {MeshKinds} AND f.full_hash IN (
                    SELECT full_hash FROM files WHERE full_hash IS NOT NULL GROUP BY full_hash HAVING count(*) > 1)
                ORDER BY f.size DESC, f.full_hash, r.path, f.path
                """;

            List<IReadOnlyList<DuplicateFile>> groups = [];
            List<DuplicateFile> group = [];
            string? groupHash = null;
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                string hash = reader.GetString(0);
                if (hash != groupHash && group.Count > 0)
                {
                    groups.Add(group);
                    group = [];
                }

                groupHash = hash;
                group.Add(new DuplicateFile(reader.GetInt64(1), reader.GetInt64(2), reader.GetString(3), reader.GetString(4), reader.GetInt64(5)));
            }

            if (group.Count > 0)
            {
                groups.Add(group);
            }

            return groups;
        }
    }

    /// <summary>
    /// Every distinct mesh content in the catalog, with one file that has it and the state of its preview,
    /// ordered by kit so that whole kits get their previews one after the other.
    /// </summary>
    public IReadOnlyList<PreviewCandidate> GetPreviewCandidates()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = $"""
                SELECT f.fingerprint, r.path, f.path, f.kind, p.renderer_version, p.error IS NOT NULL, f.size, coalesce(t.quarter_turns, 0)
                FROM files f
                JOIN roots r ON r.id = f.root_id
                LEFT JOIN mesh_previews p ON p.fingerprint = f.fingerprint
                LEFT JOIN mesh_turns t ON t.fingerprint = f.fingerprint
                WHERE f.kind IN {MeshKinds}
                  AND f.id = (SELECT min(other.id) FROM files other WHERE other.fingerprint = f.fingerprint AND other.kind IN {MeshKinds})
                ORDER BY f.kit_id, f.path
                """;

            List<PreviewCandidate> candidates = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                candidates.Add(new PreviewCandidate(
                    Fingerprint: reader.GetString(0),
                    Path: LibraryLayout.FullPath(reader.GetString(1), reader.GetString(2)),
                    Kind: Enum.Parse<FileKind>(reader.GetString(3)),
                    RendererVersion: reader.IsDBNull(4) ? null : reader.GetInt32(4),
                    HasFailed: reader.GetInt64(5) != 0,
                    Size: reader.GetInt64(6),
                    QuarterTurns: reader.GetInt32(7)));
            }

            return candidates;
        }
    }

    /// <summary>The quarter turns of every mesh the user turned, by fingerprint.</summary>
    public IReadOnlyDictionary<string, int> GetMeshTurns()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT fingerprint, quarter_turns FROM mesh_turns";
            using SqliteDataReader reader = command.ExecuteReader();
            Dictionary<string, int> turns = new(StringComparer.Ordinal);
            while (reader.Read())
            {
                turns[reader.GetString(0)] = reader.GetInt32(1);
            }

            return turns;
        }
    }

    /// <summary>
    /// Turns a mesh, and every copy of it, a number of quarter turns about its X axis from how the file has it: one
    /// turn stands up a mesh exported with Y up. Forgets its preview, so it is drawn again turned.
    /// </summary>
    public void SetMeshTurns(string fingerprint, int quarterTurns)
    {
        int turns = ((quarterTurns % 4) + 4) % 4;
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = turns == 0
                ? "DELETE FROM mesh_turns WHERE fingerprint = $fingerprint;"
                : "INSERT OR REPLACE INTO mesh_turns (fingerprint, quarter_turns) VALUES ($fingerprint, $turns);";
            command.CommandText += " DELETE FROM mesh_previews WHERE fingerprint = $fingerprint;";
            command.Parameters.AddWithValue("$fingerprint", fingerprint);
            command.Parameters.AddWithValue("$turns", turns);
            command.ExecuteNonQuery();
            transaction.Commit();
        }
    }

    public void SaveMeshFacts(string fingerprint, MeshFacts facts, int rendererVersion)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                INSERT OR REPLACE INTO mesh_previews
                    (fingerprint, renderer_version, triangles, min_x, min_y, min_z, max_x, max_y, max_z, volume, error)
                VALUES ($fingerprint, $version, $triangles, $minX, $minY, $minZ, $maxX, $maxY, $maxZ, $volume, NULL)
                """;
            command.Parameters.AddWithValue("$fingerprint", fingerprint);
            command.Parameters.AddWithValue("$version", rendererVersion);
            command.Parameters.AddWithValue("$triangles", facts.TriangleCount);
            command.Parameters.AddWithValue("$minX", facts.Minimum.X);
            command.Parameters.AddWithValue("$minY", facts.Minimum.Y);
            command.Parameters.AddWithValue("$minZ", facts.Minimum.Z);
            command.Parameters.AddWithValue("$maxX", facts.Maximum.X);
            command.Parameters.AddWithValue("$maxY", facts.Maximum.Y);
            command.Parameters.AddWithValue("$maxZ", facts.Maximum.Z);
            command.Parameters.AddWithValue("$volume", facts.Volume);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Notes that this renderer version could not read the mesh, so it is not tried again.</summary>
    public void SavePreviewError(string fingerprint, string error, int rendererVersion)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                INSERT OR REPLACE INTO mesh_previews (fingerprint, renderer_version, error)
                VALUES ($fingerprint, $version, $error)
                """;
            command.Parameters.AddWithValue("$fingerprint", fingerprint);
            command.Parameters.AddWithValue("$version", rendererVersion);
            command.Parameters.AddWithValue("$error", error);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>The facts of every measured part of a kit, by fingerprint.</summary>
    public IReadOnlyDictionary<string, MeshFacts> GetMeshFactsForKit(long kitId)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT DISTINCT p.fingerprint, p.triangles, p.min_x, p.min_y, p.min_z, p.max_x, p.max_y, p.max_z, p.volume
                FROM files f JOIN mesh_previews p ON p.fingerprint = f.fingerprint
                WHERE f.kit_id = $kit AND p.error IS NULL
                """;
            command.Parameters.AddWithValue("$kit", kitId);

            Dictionary<string, MeshFacts> facts = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                facts[reader.GetString(0)] = new MeshFacts(
                    TriangleCount: reader.GetInt64(1),
                    Minimum: new System.Numerics.Vector3(reader.GetFloat(2), reader.GetFloat(3), reader.GetFloat(4)),
                    Maximum: new System.Numerics.Vector3(reader.GetFloat(5), reader.GetFloat(6), reader.GetFloat(7)),
                    Volume: reader.GetDouble(8));
            }

            return facts;
        }
    }

    /// <summary>The facts of a mesh content; null when it has not been measured or could not be read.</summary>
    public MeshFacts? GetMeshFacts(string fingerprint)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT triangles, min_x, min_y, min_z, max_x, max_y, max_z, volume
                FROM mesh_previews
                WHERE fingerprint = $fingerprint AND error IS NULL
                """;
            command.Parameters.AddWithValue("$fingerprint", fingerprint);

            using SqliteDataReader reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            return new MeshFacts(
                TriangleCount: reader.GetInt64(0),
                Minimum: new System.Numerics.Vector3(reader.GetFloat(1), reader.GetFloat(2), reader.GetFloat(3)),
                Maximum: new System.Numerics.Vector3(reader.GetFloat(4), reader.GetFloat(5), reader.GetFloat(6)),
                Volume: reader.GetDouble(7));
        }
    }

    /// <summary>
    /// Saves a model's answer for a kit, stored by the kit's content: copies of the kit and the kit after its folder
    /// was renamed share it, and it is gone once the kit's parts change. The search index takes it in at once.
    /// </summary>
    /// <param name="promptVersion">The <see cref="EnrichmentPrompt.Version"/> the model was asked with.</param>
    /// <param name="question">What the model was asked, kept with <see cref="KitEnrichment.AnswerText"/> for a problem report.</param>
    public void SaveEnrichment(
        long kitId,
        string provider,
        string model,
        KitEnrichment enrichment,
        DateTimeOffset createdAt,
        int promptVersion = EnrichmentPrompt.Version,
        string? question = null)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                INSERT OR REPLACE INTO kit_enrichments
                    (content_key, provider, model, faction, unit_type, proxy_for, description, tags, nsfw, confidence, parts, created_at,
                     prompt_version, question, answer_text)
                SELECT content_key, $provider, $model, $faction, $unitType, $proxyFor, $description, $tags, $nsfw, $confidence, $parts, $createdAt,
                       $promptVersion, $question, $answerText
                FROM kits WHERE id = $kit AND content_key IS NOT NULL
                """;
            command.Parameters.AddWithValue("$kit", kitId);
            command.Parameters.AddWithValue("$promptVersion", promptVersion);
            command.Parameters.AddWithValue("$question", (object?)question ?? DBNull.Value);
            command.Parameters.AddWithValue("$answerText", (object?)enrichment.AnswerText ?? DBNull.Value);
            command.Parameters.AddWithValue("$provider", provider);
            command.Parameters.AddWithValue("$model", model);
            command.Parameters.AddWithValue("$faction", enrichment.Faction);
            command.Parameters.AddWithValue("$unitType", enrichment.UnitType);
            command.Parameters.AddWithValue("$proxyFor", enrichment.ProxyFor);
            command.Parameters.AddWithValue("$description", enrichment.Description);
            command.Parameters.AddWithValue("$tags", string.Join('\n', enrichment.Tags.Select(tag => tag.ToLowerInvariant())));
            command.Parameters.AddWithValue("$nsfw", enrichment.IsNsfw ? 1 : 0);
            command.Parameters.AddWithValue("$confidence", enrichment.Confidence);
            command.Parameters.AddWithValue("$parts", JsonSerializer.Serialize([.. enrichment.Parts], CatalogJsonContext.Default.ListPartEnrichment));
            command.Parameters.AddWithValue("$createdAt", createdAt.UtcTicks);
            command.ExecuteNonQuery();

            // The tags one per row for counting and filtering, and the kit leaves the AI's queue: it is done.
            using SqliteCommand tags = _connection.CreateCommand();
            tags.CommandText = """
                DELETE FROM kit_enrichment_tags WHERE content_key = (SELECT content_key FROM kits WHERE id = $kit);
                DELETE FROM enrichment_queue WHERE content_key = (SELECT content_key FROM kits WHERE id = $kit);
                """;
            tags.Parameters.AddWithValue("$kit", kitId);
            tags.ExecuteNonQuery();
            foreach (string tag in enrichment.Tags.Select(tag => tag.ToLowerInvariant()).Distinct())
            {
                using SqliteCommand insert = _connection.CreateCommand();
                insert.CommandText = """
                    INSERT OR IGNORE INTO kit_enrichment_tags (content_key, tag)
                    SELECT content_key, $tag FROM kits WHERE id = $kit AND content_key IS NOT NULL
                    """;
                insert.Parameters.AddWithValue("$kit", kitId);
                insert.Parameters.AddWithValue("$tag", tag);
                insert.ExecuteNonQuery();
            }

            // Copies share the answer, so every kit with the same content gets it in its search row.
            IndexKits("k.content_key = (SELECT content_key FROM kits WHERE id = $kit)", ("$kit", kitId));
            transaction.Commit();
        }
    }

    /// <summary>The stored answer for a kit's current content; null when it has none.</summary>
    public StoredEnrichment? GetEnrichment(long kitId)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT e.provider, e.model, e.faction, e.unit_type, e.proxy_for, e.description, e.tags, e.nsfw, e.confidence,
                       e.parts, e.created_at, e.prompt_version, e.question, e.answer_text
                FROM kits k JOIN kit_enrichments e ON e.content_key = k.content_key
                WHERE k.id = $kit
                """;
            command.Parameters.AddWithValue("$kit", kitId);

            using SqliteDataReader reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            string tags = reader.GetString(6);
            var enrichment = new KitEnrichment(
                Faction: reader.GetString(2),
                UnitType: reader.GetString(3),
                ProxyFor: reader.GetString(4),
                Description: reader.GetString(5),
                Tags: tags.Length == 0 ? [] : tags.Split('\n'),
                IsNsfw: reader.GetInt64(7) != 0,
                Confidence: reader.GetDouble(8),
                Parts: JsonSerializer.Deserialize(reader.GetString(9), CatalogJsonContext.Default.ListPartEnrichment) ?? [])
            {
                AnswerText = reader.IsDBNull(13) ? null : reader.GetString(13),
            };
            string? question = reader.IsDBNull(12) ? null : reader.GetString(12);
            return new StoredEnrichment(
                reader.GetString(0), reader.GetString(1), new DateTimeOffset(reader.GetInt64(10), TimeSpan.Zero), enrichment, reader.GetInt32(11), question);
        }
    }

    /// <summary>What the user corrected in the answer about a kit's current content; <see cref="AnswerEdits.None"/> if nothing.</summary>
    /// <summary>The factions the user typed in when correcting answers, for the answer guide.</summary>
    public IReadOnlyList<string> GetCorrectedFactions()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT DISTINCT faction FROM kit_answer_edits WHERE faction IS NOT NULL AND faction <> '' ORDER BY faction";
            using SqliteDataReader reader = command.ExecuteReader();
            List<string> factions = [];
            while (reader.Read())
            {
                factions.Add(reader.GetString(0));
            }

            return factions;
        }
    }

    /// <summary>
    /// For each kit whose unit type the user corrected and that stands in for a unit: that unit and the corrected
    /// type. The answer guide learns from it what type the unit is.
    /// </summary>
    public IReadOnlyList<(string Proxy, string UnitType)> GetCorrectedProxyUnitTypes()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT a.proxy_for, x.unit_type
                FROM kit_answer_edits x JOIN kit_answers a ON a.content_key = x.content_key
                WHERE x.unit_type IS NOT NULL AND x.unit_type <> '' AND a.proxy_for IS NOT NULL AND a.proxy_for <> ''
                ORDER BY a.proxy_for
                """;
            using SqliteDataReader reader = command.ExecuteReader();
            List<(string Proxy, string UnitType)> units = [];
            while (reader.Read())
            {
                units.Add((reader.GetString(0), reader.GetString(1)));
            }

            return units;
        }
    }

    public AnswerEdits GetAnswerEdits(long kitId)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT h.tag FROM kits k JOIN kit_hidden_ai_tags h ON h.content_key = k.content_key
                WHERE k.id = $kit ORDER BY h.tag
                """;
            command.Parameters.AddWithValue("$kit", kitId);
            List<string> hiddenTags = [];
            using (SqliteDataReader tags = command.ExecuteReader())
            {
                while (tags.Read())
                {
                    hiddenTags.Add(tags.GetString(0));
                }
            }

            command.CommandText = """
                SELECT x.faction, x.unit_type, x.proxy_for, x.description
                FROM kits k JOIN kit_answer_edits x ON x.content_key = k.content_key
                WHERE k.id = $kit
                """;
            using SqliteDataReader reader = command.ExecuteReader();
            return reader.Read()
                ? new AnswerEdits(NullableString(reader, 0), NullableString(reader, 1), NullableString(reader, 2), NullableString(reader, 3), hiddenTags)
                : AnswerEdits.None with { HiddenTags = hiddenTags };
        }
    }

    /// <summary>
    /// Replaces the user's corrections of the answer about a kit's content, for every copy of the kit; the search
    /// index takes them in at once. A kit without parts has no content to hang them on, so nothing is saved.
    /// </summary>
    /// <summary>
    /// Corrects the faction of every kit that shows <paramref name="from"/> (in any case) to <paramref name="to"/>,
    /// keeping their other corrections: "Goblins" and "Goblin Warband" become one filter. Returns how many
    /// kits changed.
    /// </summary>
    public int MergeFaction(string from, string to)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO kit_answer_edits (content_key, faction)
                SELECT content_key, $to FROM kit_answers WHERE faction = $from COLLATE NOCASE
                ON CONFLICT (content_key) DO UPDATE SET faction = excluded.faction
                """;
            command.Parameters.AddWithValue("$from", from.Trim());
            command.Parameters.AddWithValue("$to", to.Trim());
            int merged = command.ExecuteNonQuery();
            IndexKits("k.content_key IN (SELECT content_key FROM kit_answer_edits WHERE faction = $to)", ("$to", to.Trim()));
            transaction.Commit();
            return merged;
        }
    }

    public void SaveAnswerEdits(long kitId, AnswerEdits edits)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                DELETE FROM kit_answer_edits WHERE content_key = (SELECT content_key FROM kits WHERE id = $kit);
                DELETE FROM kit_hidden_ai_tags WHERE content_key = (SELECT content_key FROM kits WHERE id = $kit);
                """;
            command.Parameters.AddWithValue("$kit", kitId);
            command.ExecuteNonQuery();

            if (edits.HasTextEdits)
            {
                command.CommandText = """
                    INSERT INTO kit_answer_edits (content_key, faction, unit_type, proxy_for, description)
                    SELECT content_key, $faction, $unitType, $proxyFor, $description
                    FROM kits WHERE id = $kit AND content_key IS NOT NULL
                    """;
                command.Parameters.AddWithValue("$faction", EditValue(edits.Faction));
                command.Parameters.AddWithValue("$unitType", EditValue(edits.UnitType));
                command.Parameters.AddWithValue("$proxyFor", EditValue(edits.ProxyFor));
                command.Parameters.AddWithValue("$description", EditValue(edits.Description));
                command.ExecuteNonQuery();
            }

            command.CommandText = """
                INSERT OR IGNORE INTO kit_hidden_ai_tags (content_key, tag)
                SELECT content_key, $tag FROM kits WHERE id = $kit AND content_key IS NOT NULL
                """;
            SqliteParameter tagParameter = command.Parameters.Add("$tag", SqliteType.Text);
            foreach (string tag in edits.HiddenTags.Select(tag => tag.Trim().ToLowerInvariant()).Where(tag => tag.Length > 0))
            {
                tagParameter.Value = tag;
                command.ExecuteNonQuery();
            }

            IndexKits("k.content_key = (SELECT content_key FROM kits WHERE id = $kit)", ("$kit", kitId));
            transaction.Commit();
        }
    }

    private static object EditValue(string? text)
    {
        return text is null ? DBNull.Value : text.Trim();
    }

    /// <summary>Kits with parts whose content has no answer yet, by title.</summary>
    public IReadOnlyList<long> GetKitsWithoutEnrichment()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT k.id FROM kits k
                WHERE k.content_key IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM kit_enrichments e WHERE e.content_key = k.content_key)
                ORDER BY ifnull(k.user_title, k.title) COLLATE NOCASE, k.id
                """;

            List<long> kits = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                kits.Add(reader.GetInt64(0));
            }

            return kits;
        }
    }

    /// <summary>The tags the user gave a kit, sorted. The AI's tags are part of its answer (<see cref="GetEnrichment"/>).</summary>
    public IReadOnlyList<string> GetTags(long kitId)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT DISTINCT tag FROM kit_tags WHERE kit_id = $kit ORDER BY tag COLLATE NOCASE";
            command.Parameters.AddWithValue("$kit", kitId);

            List<string> tags = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                tags.Add(reader.GetString(0));
            }

            return tags;
        }
    }

    /// <summary>Replaces the tags the user gave a kit; tags from other origins (Claude, later) stay.</summary>
    public void SetUserTags(long kitId, IReadOnlyList<string> tags)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM kit_tags WHERE kit_id = $kit AND origin = 'user'";
            command.Parameters.AddWithValue("$kit", kitId);
            command.ExecuteNonQuery();

            command.CommandText = "INSERT OR IGNORE INTO kit_tags (kit_id, tag, origin) VALUES ($kit, $tag, 'user')";
            SqliteParameter tagParameter = command.Parameters.Add("$tag", SqliteType.Text);
            foreach (string tag in tags.Select(tag => tag.Trim()).Where(tag => tag.Length > 0))
            {
                tagParameter.Value = tag;
                command.ExecuteNonQuery();
            }

            IndexKits("k.id = $kit", ("$kit", kitId));
            transaction.Commit();
        }
    }

    /// <summary>Every tag the user gave kits, by name, with how many kits have it and the colour chosen for it.</summary>
    public IReadOnlyList<UserTag> GetUserTags()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT t.tag, count(DISTINCT t.kit_id), (SELECT c.tone FROM user_tag_tones c WHERE c.tag = t.tag)
                FROM kit_tags t WHERE t.origin = 'user'
                GROUP BY t.tag ORDER BY t.tag COLLATE NOCASE
                """;
            List<UserTag> tags = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                tags.Add(new UserTag(reader.GetString(0), reader.GetInt32(1), NullableString(reader, 2)));
            }

            return tags;
        }
    }

    /// <summary>Gives several kits one of the user's tags, e.g. from the library's selection.</summary>
    public void AddUserTag(IReadOnlyList<long> kitIds, string tag)
    {
        ChangeUserTag(kitIds, "INSERT OR IGNORE INTO kit_tags (kit_id, tag, origin) VALUES ($kit, $tag, 'user')", tag.Trim());
    }

    public void RemoveUserTag(IReadOnlyList<long> kitIds, string tag)
    {
        ChangeUserTag(kitIds, "DELETE FROM kit_tags WHERE kit_id = $kit AND tag = $tag AND origin = 'user'", tag);
    }

    /// <summary>
    /// Renames one of the user's tags on every kit; when the new name is a tag already, the two become one. The
    /// colour goes with the name unless the other tag has one.
    /// </summary>
    public void RenameUserTag(string oldName, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0 || newName == oldName)
        {
            return;
        }

        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                INSERT OR IGNORE INTO kit_tags (kit_id, tag, origin) SELECT kit_id, $new, 'user' FROM kit_tags WHERE tag = $old AND origin = 'user';
                DELETE FROM kit_tags WHERE tag = $old AND origin = 'user';
                INSERT OR IGNORE INTO user_tag_tones (tag, tone) SELECT $new, tone FROM user_tag_tones WHERE tag = $old;
                DELETE FROM user_tag_tones WHERE tag = $old;
                """;
            command.Parameters.AddWithValue("$old", oldName);
            command.Parameters.AddWithValue("$new", newName);
            command.ExecuteNonQuery();
            IndexKits("k.id IN (SELECT kit_id FROM kit_tags WHERE tag = $new)", ("$new", newName));
            transaction.Commit();
        }
    }

    /// <summary>Takes one of the user's tags off every kit.</summary>
    public void DeleteUserTag(string tag)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                CREATE TEMP TABLE IF NOT EXISTS tagged (kit_id INTEGER PRIMARY KEY);
                DELETE FROM tagged;
                INSERT OR IGNORE INTO tagged SELECT kit_id FROM kit_tags WHERE tag = $tag AND origin = 'user';
                DELETE FROM kit_tags WHERE tag = $tag AND origin = 'user';
                DELETE FROM user_tag_tones WHERE tag = $tag;
                """;
            command.Parameters.AddWithValue("$tag", tag);
            command.ExecuteNonQuery();
            IndexKits("k.id IN (SELECT kit_id FROM tagged) AND $unused IS NULL", ("$unused", DBNull.Value));
            transaction.Commit();
        }
    }

    /// <summary>The colour of one of the user's tags, by name; null for the default look.</summary>
    public void SetUserTagTone(string tag, string? tone)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = tone is null
                ? "DELETE FROM user_tag_tones WHERE tag = $tag"
                : "INSERT INTO user_tag_tones (tag, tone) VALUES ($tag, $tone) ON CONFLICT (tag) DO UPDATE SET tone = excluded.tone";
            command.Parameters.AddWithValue("$tag", tag);
            command.Parameters.AddWithValue("$tone", TextValue(tone));
            command.ExecuteNonQuery();
        }
    }

    private void ChangeUserTag(IReadOnlyList<long> kitIds, string sql, string tag)
    {
        if (tag.Length == 0)
        {
            return;
        }

        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            foreach (long kitId in kitIds)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = sql;
                command.Parameters.AddWithValue("$kit", kitId);
                command.Parameters.AddWithValue("$tag", tag);
                command.ExecuteNonQuery();
                IndexKits("k.id = $kit", ("$kit", kitId));
            }

            transaction.Commit();
        }
    }

    /// <summary>Gives a kit the user's own title; null goes back to the scanned one.</summary>
    public void SetUserTitle(long kitId, string? title)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "UPDATE kits SET user_title = $title WHERE id = $id";
            command.Parameters.AddWithValue("$id", kitId);
            command.Parameters.AddWithValue("$title", (object?)title ?? DBNull.Value);
            command.ExecuteNonQuery();
            IndexKits("k.id = $kit", ("$kit", kitId));
            transaction.Commit();
        }
    }

    /// <summary>The library roots the catalog holds kits of.</summary>
    public IReadOnlyList<string> GetRoots()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT path FROM roots ORDER BY path";

            List<string> roots = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                roots.Add(reader.GetString(0));
            }

            return roots;
        }
    }

    /// <summary>
    /// Removes a library root with all its kits, files and the user's edits to them, e.g. after the user moved
    /// the library to another drive. Without this, the old copy would stay in the search forever.
    /// </summary>
    public void ForgetRoot(string rootPath)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                DELETE FROM kit_search WHERE rowid IN (
                    SELECT k.id FROM kits k JOIN roots r ON r.id = k.root_id WHERE r.path_key = $key);
                DELETE FROM roots WHERE path_key = $key;
                """;
            command.Parameters.AddWithValue("$key", RootKey(rootPath));
            command.ExecuteNonQuery();
            transaction.Commit();
        }
    }

    /// <summary>
    /// Windows and macOS (by default) don't tell case apart in paths, so "D:\Minis" and "d:\minis" must be the
    /// same root. Inside a root, paths keep their case: Linux allows "Body.STL" and "body.stl" side by side.
    /// </summary>
    private static string RootKey(string rootPath)
    {
        string fullPath = NormalizeRoot(rootPath);
        bool ignoresCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        return ignoresCase ? fullPath.ToUpperInvariant() : fullPath;
    }

    private static string NormalizeRoot(string rootPath)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
    }

    /// <summary>
    /// Turns what the user typed into an FTS5 query: every word must match, as the start of a word. Quoting
    /// each word keeps FTS5 syntax ("-", "*", "AND") from breaking the query.
    /// </summary>
    private static string? ToMatchExpression(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string[] words = [.. SearchWord().Matches(text).Select(match => match.Value)];
        if (words.Length == 0)
        {
            return "\"\"";
        }

        return string.Join(' ', words.Select(word => $"\"{word}\"*"));
    }

    /// <summary>
    /// Appends " FROM … WHERE …" for the kits (as "k") matching the search text and every filter; the statement must
    /// start with "WITH <see cref="s_tagRows"/>".
    /// </summary>
    private static void AppendKitsMatching(StringBuilder sql, SqliteCommand command, KitQuery query, string? match)
    {
        if (match is null)
        {
            sql.Append(" FROM kits k WHERE 1 = 1");
        }
        else
        {
            sql.Append(" FROM kit_search s JOIN kits k ON k.id = s.rowid WHERE kit_search MATCH $match");
            command.Parameters.AddWithValue("$match", match);
        }

        if (query.Collection is { } collection)
        {
            sql.Append(" AND k.collection = $collection");
            command.Parameters.AddWithValue("$collection", collection);
        }

        // As one JSON array: thousands of kits would be thousands of parameters.
        if (query.KitIds is { } kitIds)
        {
            sql.Append(" AND k.id IN (SELECT value FROM json_each($kitIds))");
            command.Parameters.AddWithValue("$kitIds", $"[{string.Join(',', kitIds)}]");
        }

        // Tags of one kind widen the view (Dusk Guard or Tower Sons), different kinds narrow it.
        int index = 0;
        foreach (IGrouping<TagKind, KitTag> kind in (query.Tags ?? []).GroupBy(tag => tag.Kind))
        {
            List<string> names = [];
            foreach (KitTag tag in kind)
            {
                string name = $"$tagName{index++}";
                names.Add(name);
                command.Parameters.AddWithValue(name, tag.Name);
            }

            string kindParameter = $"$tagKind{index++}";
            command.Parameters.AddWithValue(kindParameter, kind.Key.ToString());
            sql.Append(CultureInfo.InvariantCulture, $" AND k.id IN (SELECT kit_id FROM tag_rows WHERE kind = {kindParameter} AND name IN ({string.Join(", ", names)}))");
        }
    }

    /// <summary>
    /// The order for a sort; <paramref name="descending"/> turns the first key round. Newest, most parts and the AI
    /// state already start with the biggest; kits without a faction or unit type come last either way.
    /// </summary>
    private static string OrderBy(KitSort sort, bool descending, bool isSearching)
    {
        string up = descending ? "DESC" : "ASC";
        string down = descending ? "ASC" : "DESC";
        return sort switch
        {
            KitSort.Newest => $" ORDER BY k.first_seen_at {down}, shown_title COLLATE NOCASE, k.id",
            KitSort.MostParts => $" ORDER BY part_count {down}, shown_title COLLATE NOCASE, k.id",
            KitSort.Collection => $" ORDER BY k.collection COLLATE NOCASE {up}, shown_title COLLATE NOCASE, k.id",
            KitSort.Faction => $" ORDER BY faction IS NULL, faction COLLATE NOCASE {up}, shown_title COLLATE NOCASE, k.id",
            KitSort.UnitType => $" ORDER BY unit_type IS NULL, unit_type COLLATE NOCASE {up}, shown_title COLLATE NOCASE, k.id",
            KitSort.AiState => $" ORDER BY described * 2 + queued {down}, shown_title COLLATE NOCASE, k.id",
            KitSort.BestMatch when isSearching => " ORDER BY s.rank, k.id",
            _ => $" ORDER BY shown_title COLLATE NOCASE {up}, k.id",
        };
    }

    private static IReadOnlyList<string> Lines(string? text)
    {
        return text is null ? [] : text.Split('\n');
    }

    private static string? NullableString(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static DateOnly? NullableDate(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : DateOnly.ParseExact(reader.GetString(ordinal), DateFormat, CultureInfo.InvariantCulture);
    }

    private static object DateValue(DateOnly? date)
    {
        return date is { } value ? value.ToString(DateFormat, CultureInfo.InvariantCulture) : DBNull.Value;
    }

    private static object TextValue(string? text)
    {
        return (object?)text ?? DBNull.Value;
    }

    /// <summary>Adds the root if it is new and starts a new generation: rows not touched in it are gone from disk.</summary>
    private (long RootId, long Generation) BeginRootScan(string rootPath, DateTimeOffset scannedAt)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO roots (path, path_key, generation, scanned_at) VALUES ($path, $key, 1, $scannedAt)
            ON CONFLICT (path_key) DO UPDATE SET path = excluded.path, generation = generation + 1, scanned_at = excluded.scanned_at
            RETURNING id, generation
            """;
        command.Parameters.AddWithValue("$path", NormalizeRoot(rootPath));
        command.Parameters.AddWithValue("$key", RootKey(rootPath));
        command.Parameters.AddWithValue("$scannedAt", scannedAt.UtcTicks);

        using SqliteDataReader reader = command.ExecuteReader();
        reader.Read();
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    private long UpsertKit(long rootId, long generation, Kit kit, DateTimeOffset scannedAt)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO kits (root_id, path, collection, title, is_loose, site, source_url, source_title, creator, license,
                              published_on, description, downloaded_on, first_seen_at, generation, content_key)
            VALUES ($root, $path, $collection, $title, $loose, $site, $url, $sourceTitle, $creator, $license,
                    $published, $description, $downloaded, $seen, $generation, $contentKey)
            ON CONFLICT (root_id, path) DO UPDATE SET
                collection = excluded.collection, title = excluded.title, is_loose = excluded.is_loose,
                site = excluded.site, source_url = excluded.source_url, source_title = excluded.source_title,
                creator = excluded.creator, license = excluded.license, published_on = excluded.published_on,
                description = excluded.description, downloaded_on = excluded.downloaded_on, generation = excluded.generation,
                content_key = excluded.content_key
            RETURNING id
            """;
        command.Parameters.AddWithValue("$contentKey", TextValue(ContentKey(kit)));
        command.Parameters.AddWithValue("$root", rootId);
        command.Parameters.AddWithValue("$path", kit.RelativePath);
        command.Parameters.AddWithValue("$collection", kit.Collection);
        command.Parameters.AddWithValue("$title", kit.Title);
        command.Parameters.AddWithValue("$loose", kit.IsLooseFile ? 1 : 0);
        command.Parameters.AddWithValue("$site", TextValue(kit.Source.Site));
        command.Parameters.AddWithValue("$url", TextValue(kit.Source.Url));
        command.Parameters.AddWithValue("$sourceTitle", TextValue(kit.Source.Title));
        command.Parameters.AddWithValue("$creator", TextValue(kit.Source.Creator));
        command.Parameters.AddWithValue("$license", TextValue(kit.Source.License));
        command.Parameters.AddWithValue("$published", DateValue(kit.Source.PublishedOn));
        command.Parameters.AddWithValue("$description", TextValue(kit.Source.Description));
        command.Parameters.AddWithValue("$downloaded", DateValue(kit.DownloadedOn));
        command.Parameters.AddWithValue("$seen", scannedAt.UtcTicks);
        command.Parameters.AddWithValue("$generation", generation);
        return (long)command.ExecuteScalar()!;
    }

    private void UpsertFile(long rootId, long kitId, long generation, KitFile kitFile)
    {
        LibraryFile file = kitFile.File;
        using SqliteCommand command = _connection.CreateCommand();

        // A full hash is only valid for the content it was computed from. The fingerprint misses an edit in the
        // middle of a file, so a changed size or time also counts as new content.
        command.CommandText = """
            INSERT INTO files (root_id, kit_id, path, name, kind, size, mtime, fingerprint, triangles, role, support,
                               picture_of, is_best_picture, generation)
            VALUES ($root, $kit, $path, $name, $kind, $size, $mtime, $fingerprint, $triangles, $role, $support,
                    $pictureOf, $best, $generation)
            ON CONFLICT (root_id, path) DO UPDATE SET
                kit_id = excluded.kit_id, name = excluded.name, kind = excluded.kind, size = excluded.size,
                mtime = excluded.mtime, triangles = excluded.triangles, role = excluded.role, support = excluded.support,
                picture_of = excluded.picture_of, is_best_picture = excluded.is_best_picture, generation = excluded.generation,
                full_hash = CASE
                    WHEN fingerprint = excluded.fingerprint AND size = excluded.size AND mtime = excluded.mtime THEN full_hash
                END,
                fingerprint = excluded.fingerprint
            """;
        command.Parameters.AddWithValue("$root", rootId);
        command.Parameters.AddWithValue("$kit", kitId);
        command.Parameters.AddWithValue("$path", file.RelativePath);
        command.Parameters.AddWithValue("$name", KitNames.CleanTitle(Path.GetFileNameWithoutExtension(file.RelativePath)));
        command.Parameters.AddWithValue("$kind", file.Kind.ToString());
        command.Parameters.AddWithValue("$size", file.Size);
        command.Parameters.AddWithValue("$mtime", file.ModifiedUtc.Ticks);
        command.Parameters.AddWithValue("$fingerprint", file.Fingerprint);
        command.Parameters.AddWithValue("$triangles", (object?)file.TriangleCount ?? DBNull.Value);
        command.Parameters.AddWithValue("$role", kitFile.Role.ToString());
        command.Parameters.AddWithValue("$support", kitFile.Support.ToString());
        command.Parameters.AddWithValue("$pictureOf", TextValue(kitFile.PictureOf));
        command.Parameters.AddWithValue("$best", kitFile.IsBestPicture ? 1 : 0);
        command.Parameters.AddWithValue("$generation", generation);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Removes what this scan did not see, except what lies in or below a folder it could not read. Such rows
    /// keep their old generation and are removed by the first scan that can look again and doesn't find them.
    /// </summary>
    private void RemoveUnseen(long rootId, long generation, IReadOnlyList<string> unreadableFolders)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            CREATE TEMP TABLE IF NOT EXISTS unreadable_folders (path TEXT NOT NULL);
            DELETE FROM unreadable_folders;
            """;
        command.ExecuteNonQuery();

        command.CommandText = "INSERT INTO unreadable_folders (path) VALUES ($path)";
        SqliteParameter pathParameter = command.Parameters.Add("$path", SqliteType.Text);
        foreach (string folder in unreadableFolders)
        {
            pathParameter.Value = folder;
            command.ExecuteNonQuery();
        }

        command.Parameters.Clear();
        const string IsReadable = """
            NOT EXISTS (SELECT 1 FROM unreadable_folders u
                        WHERE {0}.path = u.path OR substr({0}.path, 1, length(u.path) + 1) = u.path || '/')
            """;
        string filesReadable = string.Format(CultureInfo.InvariantCulture, IsReadable, "files");
        string kitsReadable = string.Format(CultureInfo.InvariantCulture, IsReadable, "kits");
        command.CommandText = $"""
            DELETE FROM kit_search WHERE rowid IN (
                SELECT id FROM kits WHERE root_id = $root AND generation < $generation AND {kitsReadable});
            DELETE FROM files WHERE root_id = $root AND generation < $generation AND {filesReadable};
            DELETE FROM kits WHERE root_id = $root AND generation < $generation AND {kitsReadable}
                AND NOT EXISTS (SELECT 1 FROM files WHERE files.kit_id = kits.id);
            """;
        command.Parameters.AddWithValue("$root", rootId);
        command.Parameters.AddWithValue("$generation", generation);
        command.ExecuteNonQuery();
    }

    /// <summary>Rebuilds the search index rows of the kits matching <paramref name="condition"/> (on "kits k").</summary>
    private void IndexKits(string condition, (string Name, object Value) parameter)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = $"""
            DELETE FROM kit_search WHERE rowid IN (SELECT k.id FROM kits k WHERE {condition});
            INSERT INTO kit_search (rowid, title, collection, creator, tags, description, parts)
            SELECT k.id,
                   concat_ws(' ', k.title, k.user_title, k.source_title),
                   k.collection,
                   ifnull(k.creator, ''),
                   concat_ws(' ', (SELECT group_concat(t.tag, ' ') FROM kit_tags t WHERE t.kit_id = k.id),
                             a.faction, a.unit_type, a.proxy_for,
                             (SELECT group_concat(t.tag, ' ') FROM kit_answer_tags t WHERE t.content_key = k.content_key)),
                   concat_ws(' ', k.description, a.description),
                   ifnull((SELECT group_concat(f.name, ' ') FROM files f WHERE f.kit_id = k.id AND f.kind IN {MeshKinds}), '')
            FROM kits k LEFT JOIN kit_answers a ON a.content_key = k.content_key
            WHERE {condition};
            """;
        command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Brings the schema up to date, one version per transaction, so a crash can't leave a half-made step behind.
    /// A catalog from a newer SprueGoblin is refused: older code would misread it and lower its version.
    /// </summary>
    private void Migrate()
    {
        int version = Convert.ToInt32(Scalar("PRAGMA user_version;"), CultureInfo.InvariantCulture);
        if (version > SchemaVersion)
        {
            throw new NotSupportedException($"The catalog has schema version {version}; this SprueGoblin knows up to {SchemaVersion}.");
        }

        if (version < 1)
        {
            // Enums are stored by name, so reordering them can't corrupt the catalog. "generation" is the scan
            // that last saw a row; rows an older generation saw are gone from disk. AUTOINCREMENT keeps the ids of
            // removed kits and files from being given out again.
            MigrateTo(1, """
                CREATE TABLE roots (
                    id         INTEGER PRIMARY KEY AUTOINCREMENT,
                    path       TEXT    NOT NULL,
                    path_key   TEXT    NOT NULL UNIQUE,
                    generation INTEGER NOT NULL,
                    scanned_at INTEGER NOT NULL
                );
                CREATE TABLE kits (
                    id            INTEGER PRIMARY KEY AUTOINCREMENT,
                    root_id       INTEGER NOT NULL REFERENCES roots (id) ON DELETE CASCADE,
                    path          TEXT    NOT NULL,
                    collection    TEXT    NOT NULL,
                    title         TEXT    NOT NULL,
                    is_loose      INTEGER NOT NULL,
                    site          TEXT,
                    source_url    TEXT,
                    source_title  TEXT,
                    creator       TEXT,
                    license       TEXT,
                    published_on  TEXT,
                    description   TEXT,
                    downloaded_on TEXT,
                    first_seen_at INTEGER NOT NULL,
                    generation    INTEGER NOT NULL,
                    user_title    TEXT,
                    UNIQUE (root_id, path)
                );
                CREATE TABLE files (
                    id              INTEGER PRIMARY KEY AUTOINCREMENT,
                    root_id         INTEGER NOT NULL REFERENCES roots (id) ON DELETE CASCADE,
                    kit_id          INTEGER NOT NULL REFERENCES kits (id) ON DELETE CASCADE,
                    path            TEXT    NOT NULL,
                    name            TEXT    NOT NULL,
                    kind            TEXT    NOT NULL,
                    size            INTEGER NOT NULL,
                    mtime           INTEGER NOT NULL,
                    fingerprint     TEXT    NOT NULL,
                    full_hash       TEXT,
                    triangles       INTEGER,
                    role            TEXT    NOT NULL,
                    support         TEXT    NOT NULL,
                    picture_of      TEXT,
                    is_best_picture INTEGER NOT NULL,
                    generation      INTEGER NOT NULL,
                    UNIQUE (root_id, path)
                );
                CREATE INDEX files_kit ON files (kit_id);
                CREATE INDEX files_fingerprint ON files (fingerprint);
                CREATE TABLE kit_tags (
                    kit_id INTEGER NOT NULL REFERENCES kits (id) ON DELETE CASCADE,
                    tag    TEXT    NOT NULL,
                    origin TEXT    NOT NULL,
                    PRIMARY KEY (kit_id, tag, origin)
                );
                CREATE VIRTUAL TABLE kit_search USING fts5 (
                    title, collection, creator, tags, description, parts,
                    tokenize = 'unicode61 remove_diacritics 2'
                );
                """);
        }

        if (version < 2)
        {
            // Previews and the facts measured while rendering them, by content: copies and moved files share
            // one. "error" is set instead of the facts when the mesh could not be read.
            MigrateTo(2, """
                CREATE TABLE mesh_previews (
                    fingerprint      TEXT    PRIMARY KEY,
                    renderer_version INTEGER NOT NULL,
                    triangles        INTEGER,
                    min_x REAL, min_y REAL, min_z REAL,
                    max_x REAL, max_y REAL, max_z REAL,
                    volume           REAL,
                    error            TEXT
                );
                """);
        }

        if (version < 3)
        {
            // A model's answer about a kit, stored by the kit's content (a hash of its parts' fingerprints): a
            // renamed folder or a copy keeps it, changed parts lose it. Kits get their key at the next scan.
            MigrateTo(3, """
                ALTER TABLE kits ADD COLUMN content_key TEXT;
                CREATE INDEX kits_content_key ON kits (content_key);
                CREATE TABLE kit_enrichments (
                    content_key TEXT    PRIMARY KEY,
                    provider    TEXT    NOT NULL,
                    model       TEXT    NOT NULL,
                    faction     TEXT    NOT NULL,
                    unit_type   TEXT    NOT NULL,
                    proxy_for   TEXT    NOT NULL,
                    description TEXT    NOT NULL,
                    tags        TEXT    NOT NULL,
                    nsfw        INTEGER NOT NULL,
                    confidence  REAL    NOT NULL,
                    parts       TEXT    NOT NULL,
                    created_at  INTEGER NOT NULL
                );
                """);
        }

        if (version < 4)
        {
            // The AI's tags one per row, so the library can count and filter by them; filled from the answers
            // stored so far. The queue of kits waiting for the AI, by content like the answers, so a rescan or
            // a renamed folder doesn't lose a kit's place.
            MigrateTo(4, """
                CREATE TABLE kit_enrichment_tags (
                    content_key TEXT NOT NULL,
                    tag         TEXT NOT NULL,
                    PRIMARY KEY (content_key, tag)
                ) WITHOUT ROWID;
                INSERT OR IGNORE INTO kit_enrichment_tags (content_key, tag)
                WITH RECURSIVE split (content_key, tag, rest) AS (
                    SELECT content_key, '', tags || char(10) FROM kit_enrichments
                    UNION ALL
                    SELECT content_key, substr(rest, 1, instr(rest, char(10)) - 1), substr(rest, instr(rest, char(10)) + 1)
                    FROM split WHERE rest <> ''
                )
                SELECT content_key, lower(tag) FROM split WHERE tag <> '';
                CREATE TABLE enrichment_queue (
                    content_key TEXT    PRIMARY KEY,
                    position    INTEGER NOT NULL,
                    problem     TEXT
                );
                """);
        }

        if (version < 5)
        {
            // The colour the user chose for one of their tags, by the tag's name and the tone's name.
            MigrateTo(5, """
                CREATE TABLE user_tag_tones (
                    tag  TEXT PRIMARY KEY,
                    tone TEXT NOT NULL
                ) WITHOUT ROWID;
                """);
        }

        if (version < 6)
        {
            // The user's corrections of the AI's answers, by content like the answers, kept apart from them so a new
            // answer can't overwrite a correction. A null column keeps the AI's value. The views put the corrections
            // over the answers; everything that shows or searches an answer reads them.
            MigrateTo(6, """
                CREATE TABLE kit_answer_edits (
                    content_key TEXT PRIMARY KEY,
                    faction     TEXT,
                    unit_type   TEXT,
                    proxy_for   TEXT,
                    description TEXT
                ) WITHOUT ROWID;
                CREATE TABLE kit_hidden_ai_tags (
                    content_key TEXT NOT NULL,
                    tag         TEXT NOT NULL,
                    PRIMARY KEY (content_key, tag)
                ) WITHOUT ROWID;
                CREATE VIEW kit_answers (content_key, faction, unit_type, proxy_for, description) AS
                    SELECT e.content_key, ifnull(x.faction, e.faction), ifnull(x.unit_type, e.unit_type),
                           ifnull(x.proxy_for, e.proxy_for), ifnull(x.description, e.description)
                    FROM kit_enrichments e LEFT JOIN kit_answer_edits x ON x.content_key = e.content_key
                    UNION ALL
                    SELECT x.content_key, ifnull(x.faction, ''), ifnull(x.unit_type, ''), ifnull(x.proxy_for, ''),
                           ifnull(x.description, '')
                    FROM kit_answer_edits x
                    WHERE NOT EXISTS (SELECT 1 FROM kit_enrichments e WHERE e.content_key = x.content_key);
                CREATE VIEW kit_answer_tags (content_key, tag) AS
                    SELECT t.content_key, t.tag FROM kit_enrichment_tags t
                    WHERE NOT EXISTS (SELECT 1 FROM kit_hidden_ai_tags h WHERE h.content_key = t.content_key AND h.tag = t.tag);
                """);
        }

        if (version < 7)
        {
            // Which version of the question an answer was given to; answers from before count as the oldest.
            MigrateTo(7, "ALTER TABLE kit_enrichments ADD COLUMN prompt_version INTEGER NOT NULL DEFAULT 0;");
        }

        if (version < 8)
        {
            // OBJ files have no agreed up axis; the user turns a part that lies on its back.
            MigrateTo(8, """
                CREATE TABLE mesh_turns (
                    fingerprint   TEXT    PRIMARY KEY,
                    quarter_turns INTEGER NOT NULL
                ) WITHOUT ROWID;
                """);
        }

        if (version < 9)
        {
            // What the model was asked and its answer as it came, so a wrong answer can be reported and asked again
            // exactly; null for the answers from before.
            MigrateTo(9, """
                ALTER TABLE kit_enrichments ADD COLUMN question TEXT;
                ALTER TABLE kit_enrichments ADD COLUMN answer_text TEXT;
                """);
        }
    }

    /// <summary>
    /// What a kit is made of: a hash of its parts' fingerprints, in a fixed order. Null for a kit without parts,
    /// which has nothing a model could describe.
    /// </summary>
    private static string? ContentKey(Kit kit)
    {
        string[] fingerprints = [.. kit.Files.Where(file => file.File.Kind.IsMesh()).Select(file => file.File.Fingerprint).Order(StringComparer.Ordinal)];
        if (fingerprints.Length == 0)
        {
            return null;
        }

        byte[] hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', fingerprints)));
        return Convert.ToHexStringLower(hash.AsSpan(0, 16));
    }

    private void MigrateTo(int version, string sql)
    {
        using SqliteTransaction transaction = _connection.BeginTransaction();
        Execute(sql);
        Execute($"PRAGMA user_version = {version};");
        transaction.Commit();
    }

    private void Execute(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    // Letters and digits, so "plag-mar" searches for "plag" and "mar". The tokenizer splits the same way.
    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex SearchWord();
}
