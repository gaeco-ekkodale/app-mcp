// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection;
using Gaeco.Graph.Projection;
using Gaeco.Graph.Projection.Entities;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;

using Gaeco.Mcp.Domain.Models;
using OntologyRelation = Gaeco.Mcp.Domain.Models.OntologyRelation;

using Microsoft.EntityFrameworkCore;

namespace Gaeco.Mcp.Infrastructure;

/// <summary>
/// The ingest side of Postgres.
/// </summary>
/// <remarks>
/// This context connects as the owner and is used by the consumers only. Tools never go through
/// it: they open their own connection as the reader login, where the row level security policies
/// apply, and they write their SQL themselves because that is the whole point of the two query
/// tools.
/// <para/>
/// The schema comes from the migrations in <c>Migrations/</c>, including the parts Entity Framework
/// has no modelling for - the trigram indexes, the two session functions and the row level security
/// policies - which are carried as raw SQL inside the same migration rather than applied beside it.
/// Everything that describes the shape of the database is therefore in one ordered history.
/// </remarks>
public class McpDbContext(DbContextOptions<McpDbContext> options) : DbContext(options)
{
    /// <summary>The nodes of the graph, the union of what the use cases' state topics hold.</summary>
    public DbSet<Node> Nodes => Set<Node>();

    /// <summary>The values held on those nodes, one row per property.</summary>
    public DbSet<NodeProperty> NodeProperties => Set<NodeProperty>();

    /// <summary>The edges of the graph projection.</summary>
    public DbSet<Edge> Edges => Set<Edge>();

    /// <summary>The use cases the union holds (<see cref="GraphUnion"/>).</summary>
    public DbSet<UnionUseCase> UnionUseCases => Set<UnionUseCase>();

    /// <summary>Which guideline defines which classification.</summary>
    public DbSet<GuidelineClassification> GuidelineClassifications => Set<GuidelineClassification>();

    /// <summary>The classification properties of every guideline, flattened.</summary>
    public DbSet<GuidelineEntry> GuidelineEntries => Set<GuidelineEntry>();

    /// <summary>The resolved rights the policies read.</summary>
    public DbSet<VisibleProperty> VisibleProperties => Set<VisibleProperty>();

    /// <summary>The resolved rights reduced to classifications, for the node and edge policies.</summary>
    public DbSet<VisibleClassification> VisibleClassifications => Set<VisibleClassification>();

    /// <summary>The classifications describe_schema offers.</summary>
    public DbSet<Classification> Classifications => Set<Classification>();

    /// <summary>The properties of those classifications.</summary>
    public DbSet<ClassificationProperty> ClassificationProperties => Set<ClassificationProperty>();

    /// <summary>The relations the ontology permits.</summary>
    public DbSet<OntologyRelation> OntologyRelations => Set<OntologyRelation>();

    /// <summary>
    /// Which copy of the projection this is; a database without it is cleared with the graph store.
    /// </summary>
    public DbSet<ProjectionIdentity> ProjectionIdentities => Set<ProjectionIdentity>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Trigram search is how a caller finds "Wiesbaden" without knowing whether the value is
        // spelled as the whole address line or as a city on its own.
        modelBuilder.HasPostgresExtension("pg_trgm");

        modelBuilder.Entity<Node>()
            .HasIndex(n => n.ClassificationIdentifier)
            .HasDatabaseName("node_class_idx");

        modelBuilder.Entity<Node>()
            .HasIndex(n => n.Name)
            .HasDatabaseName("node_name_trgm_idx")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");

        modelBuilder.Entity<NodeProperty>()
            .HasIndex(p => p.PropertyIdentifier)
            .HasDatabaseName("node_prop_ident_idx");

        modelBuilder.Entity<NodeProperty>()
            .HasIndex(p => p.Value)
            .HasDatabaseName("node_prop_value_trgm_idx")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");

        // Not optional. Every traversal against the direction an edge was modelled in - from the
        // address to the building - runs over this index rather than over the primary key.
        modelBuilder.Entity<Edge>()
            .HasIndex(e => new { e.ObjectId, e.PropertyUri })
            .HasDatabaseName("edge_object_idx");

        // The access rights and user groups as the AccessService publishes them
        // (Gaeco.Access.Projection): gaeco_access_classification_rights (the rights of one key as
        // jsonb), gaeco_access_user_group, the consumer's checkpoint gaeco_access_checkpoint and the
        // rebuild tables. Written by the package only; visible_property is resolved from the rights,
        // the caller's groups from the user groups.
        modelBuilder.ApplyAccessProjection(tablePrefix: "gaeco_access_");

        // The state topics of the assigned use cases as the event router publishes them
        // (Gaeco.Graph.Projection): graph_node, graph_relation and graph_batch per use case and the
        // checkpoint graph_checkpoint. Written by the package only; GraphUnion derives node,
        // node_property and edge from the rows of the assigned use cases. The union looks a node and
        // the relations at its ends up across use cases, which the package's keys (use case first)
        // do not serve.
        modelBuilder.ApplyGraphProjection(tablePrefix: "graph_");

        modelBuilder.Entity<ProjectedNode>()
            .HasIndex(n => n.NodeId)
            .HasDatabaseName("graph_node_node_idx");

        modelBuilder.Entity<ProjectedRelation>()
            .HasIndex(r => new { r.Subject, r.Predicate, r.Object })
            .HasDatabaseName("graph_relation_subject_idx");

        modelBuilder.Entity<ProjectedRelation>()
            .HasIndex(r => r.Object)
            .HasDatabaseName("graph_relation_object_idx");

        // The use cases as the UseCaseService publishes them (Gaeco.UseCase.Projection):
        // gaeco_usecase_use_case and the consumer's checkpoint, gaeco_usecase_checkpoint. Written by
        // the package only; list_use_cases takes the names from it.
        modelBuilder.ApplyUseCaseProjection(tablePrefix: "gaeco_usecase_");

        // The guidelines as the GuidelineService publishes them (Gaeco.Guideline.Projection), and the
        // ontologies as the OntologyService publishes them (Gaeco.Ontology.Projection). Written by the
        // packages only; their handlers derive the catalogue (guideline_*, ontology_relation) from them.
        modelBuilder.ApplyGuidelineProjection(tablePrefix: "gaeco_guideline_");
        modelBuilder.ApplyOntologyProjection(tablePrefix: "gaeco_ontology_");

        // The key starts with the guideline, but rights resolve by classification and property
        // identifier across every guideline.
        modelBuilder.Entity<GuidelineEntry>()
            .HasIndex(g => new { g.ClassificationIdentifier, g.PropertyIdentifier })
            .HasDatabaseName("guideline_entry_property_idx");

        modelBuilder.Entity<GuidelineClassification>()
            .HasIndex(g => g.ClassificationIdentifier)
            .HasDatabaseName("guideline_classification_class_idx");

        // The lookup of the node_property policy: one index-only probe per row. The policies compare
        // identifiers in "C"; under the database collation each comparison of two long URIs goes
        // through the locale and costs more than the rest of the probe.
        modelBuilder.Entity<VisibleProperty>()
            .HasIndex(v => new { v.UseCaseId, v.ClassificationIdentifier, v.PropertyIdentifier, v.UserGroupId })
            .HasDatabaseName("visible_property_lookup_idx")
            .UseCollation(null!, "C", "C", null!);

        // The lookup of the node and edge policies, like visible_property_lookup_idx.
        modelBuilder.Entity<VisibleClassification>()
            .HasIndex(v => new { v.UseCaseId, v.ClassificationIdentifier, v.UserGroupId })
            .HasDatabaseName("visible_classification_lookup_idx")
            .UseCollation(null!, "C", null!);

        modelBuilder.Entity<VisibleProperty>()
            .HasIndex(v => new { v.UseCaseId, v.ClassificationIdentifier })
            .HasDatabaseName("visible_property_class_idx");

        modelBuilder.Entity<Classification>()
            .HasIndex(c => c.ViewName)
            .IsUnique();

        // Not unique, unlike the classification views. One view per object property, and a
        // property declared over many domains and ranges is many catalogue rows behind that one
        // view - the rows differ in which classifications they join, the view does not.
        modelBuilder.Entity<OntologyRelation>()
            .HasIndex(r => r.ViewName)
            .HasDatabaseName("ontology_relation_view_idx");

        // The property URI is the second column of the key, so a lookup by it alone cannot use
        // that index. And it is looked up constantly: the graph ingest asks for the edge type of
        // a property on every relation event it applies. Against the two hundred thousand rows
        // IFC contributes, that is a sequential scan per message.
        modelBuilder.Entity<OntologyRelation>()
            .HasIndex(r => r.PropertyUri)
            .HasDatabaseName("ontology_relation_property_idx");

        // describe_schema asks for the relations between the dozen classifications the caller can
        // see. Without this it reads the whole table to find them.
        modelBuilder.Entity<OntologyRelation>()
            .HasIndex(r => new { r.DomainUri, r.RangeUri })
            .HasDatabaseName("ontology_relation_ends_idx");

        modelBuilder.Entity<NodeProperty>()
            .HasKey(p => new { p.NodeId, p.PropertyIdentifier });

        // The target of the foreign keys from node_property and edge on (node id, classification).
        // They are raw SQL in the migration (RowLevelSecurityOnTheRow): modelled here, they would
        // each bring an index on 2 million rows that nothing reads.
        modelBuilder.Entity<Node>()
            .HasIndex(n => new { n.Id, n.ClassificationIdentifier })
            .IsUnique()
            .HasDatabaseName("node_id_class_key");

        modelBuilder.Entity<Edge>()
            .HasKey(e => new { e.SubjectId, e.PropertyUri, e.ObjectId });

        modelBuilder.Entity<VisibleProperty>()
            .HasKey(v => new { v.UserGroupId, v.UseCaseId, v.ClassificationIdentifier, v.PropertyIdentifier });

        modelBuilder.Entity<VisibleClassification>()
            .HasKey(v => new { v.UserGroupId, v.UseCaseId, v.ClassificationIdentifier });

        modelBuilder.Entity<GuidelineEntry>()
            .HasKey(g => new { g.GuidelineId, g.ClassificationIdentifier, g.ClassificationPropertyId });

        modelBuilder.Entity<GuidelineClassification>()
            .HasKey(g => new { g.GuidelineId, g.ClassificationIdentifier });

        modelBuilder.Entity<ClassificationProperty>()
            .HasKey(p => new { p.ClassificationIdentifier, p.PropertyIdentifier });

        modelBuilder.Entity<Classification>()
            .HasMany(c => c.Properties)
            .WithOne(p => p.Classification)
            .HasForeignKey(p => p.ClassificationIdentifier)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<OntologyRelation>()
            .HasKey(r => new { r.OntologyId, r.PropertyUri, r.DomainUri, r.RangeUri });

        base.OnModelCreating(modelBuilder);
    }
}
