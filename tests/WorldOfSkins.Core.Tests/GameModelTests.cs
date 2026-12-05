using System.Numerics;
using System.Text;
using WorldOfSkins.Core;

namespace WorldOfSkins.Core.Tests;

public class GameGeometryTests
{
    [Theory]
    [InlineData("RadarShape.vertices", 0xa97f79c8u)]
    [InlineData("RadarShape.indices", 0xb24555ceu)]
    [InlineData("rotor_lod1Shape.vertices", 0x5b633115u)]
    [InlineData("rotor_lod1Shape.indices", 0x0c096641u)]
    [InlineData("", 0u)]
    public void Murmur3_gives_the_ids_of_the_game(string text, uint expected)
    {
        Assert.Equal(expected, Murmur3.Hash32(text));
    }

    [Fact]
    public void Mesh_ids_come_from_the_render_set_name()
    {
        Assert.Equal(0x6bccb39bu, GameGeometry.VerticesId("rotorShape"));
        Assert.Equal(0x7b2634b2u, GameGeometry.IndicesId("rotorShape"));
    }

    internal static GameMesh Quad(string name, float z = 0)
    {
        // A square facing +Z in game coordinates, with the image upright on it as seen from +Z.
        return new GameMesh
        {
            Name = name,
            Positions = [new(0, 0, z), new(1, 0, z), new(1, 1, z), new(0, 1, z)],
            Normals = [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ],
            Uvs = [new(0, 1), new(1, 1), new(1, 0), new(0, 0)],
            Indices = [0, 1, 2, 0, 2, 3],
        };
    }

    internal static GameGeometry Sample()
    {
        var geometry = new GameGeometry();
        var quad = Quad("HullShape");
        geometry.AddMesh("HullShape", GameVertices.Encode(quad), 4, quad.Indices);
        var second = Quad("Hull_lod1Shape", 2);
        geometry.AddMesh("Hull_lod1Shape", GameVertices.Encode(second), 4, second.Indices);
        geometry.CollisionModels.Add(new GeometryBlock { Name = "default", Data = [1, 2, 3, 4, 5] });
        geometry.ArmorModels.Add(new GeometryBlock { Name = "CM_PA_united.armor", Data = [9, 8, 7] });
        return geometry;
    }

    [Fact]
    public void A_file_reads_back_as_written()
    {
        var bytes = Sample().ToArray();
        var read = GameGeometry.Parse(bytes);
        Assert.Equal(2, read.VertexBuffers.Count);
        Assert.Equal(2, read.IndexBuffers.Count);
        Assert.Equal(GameVertices.Format, read.VertexBuffers[0].Format);
        Assert.Equal(GameVertices.Stride, read.VertexBuffers[0].Stride);
        Assert.False(read.VertexBuffers[0].Skinned);
        Assert.True(read.VertexBuffers[0].Bumped);
        Assert.Equal("default", read.CollisionModels.Single().Name);
        Assert.Equal([1, 2, 3, 4, 5], read.CollisionModels.Single().Data);
        Assert.Equal("CM_PA_united.armor", read.ArmorModels.Single().Name);
        Assert.Equal([9, 8, 7], read.ArmorModels.Single().Data);
        Assert.Equal(bytes, read.ToArray());

        Assert.Equal([0, 1, 2, 0, 2, 3], read.ReadIndices("Hull_lod1Shape")!);
        var vertices = read.ReadVertices("Hull_lod1Shape");
        Assert.NotNull(vertices);
        Assert.True(GameVertices.TryDecode(vertices.Value.Data, vertices.Value.Stride, vertices.Value.Format, out var positions, out _, out _));
        Assert.Equal(new Vector3(1, 1, 2), positions[2]);
        Assert.Null(read.ReadIndices("Missing"));
    }

    [Fact]
    public void The_layout_is_the_one_of_the_game_files()
    {
        // Header, the two mapping tables, the vertex heads, each vertex block with its layout name, the index
        // heads, the index blocks, and the model blocks with their names: measured on a file of the game.
        var geometry = new GameGeometry();
        var quad = Quad("A");
        geometry.AddMesh("A", GameVertices.Encode(quad), 4, quad.Indices);
        var bytes = geometry.ToArray();
        int vertexBytes = 4 * GameVertices.Stride, nameBytes = GameVertices.Format.Length + 1;
        Assert.Equal(0x48 + 16 + 16 + 32 + vertexBytes + nameBytes + 16 + 12, bytes.Length);
        Assert.Equal(0x48L, BitConverter.ToInt64(bytes, 0x18));
        Assert.Equal(0x58L, BitConverter.ToInt64(bytes, 0x20));
        Assert.Equal(0x68L, BitConverter.ToInt64(bytes, 0x28));
        Assert.Equal(0x68L + 32 + vertexBytes + nameBytes, BitConverter.ToInt64(bytes, 0x30));
        Assert.Equal(0L, BitConverter.ToInt64(bytes, 0x38));
        Assert.Equal(0L, BitConverter.ToInt64(bytes, 0x40));
        Assert.Equal(32L, BitConverter.ToInt64(bytes, 0x68));
        Assert.Equal(GameVertices.Format, Encoding.ASCII.GetString(bytes, 0x68 + 32 + vertexBytes, nameBytes - 1));
    }

    [Fact]
    public void A_second_mesh_of_the_same_name_is_refused()
    {
        var geometry = Sample();
        var quad = Quad("HullShape");
        Assert.Throws<InvalidOperationException>(() => geometry.AddMesh("HullShape", GameVertices.Encode(quad), 4, quad.Indices));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(0x47)]
    public void A_short_file_is_refused(int length)
    {
        Assert.Throws<InvalidDataException>(() => GameGeometry.Parse(new byte[length]));
    }

    [Fact]
    public void A_file_that_points_past_its_end_is_refused()
    {
        var bytes = Sample().ToArray();
        BitConverter.GetBytes(bytes.Length + 100L).CopyTo(bytes, 0x28);
        Assert.Throws<InvalidDataException>(() => GameGeometry.Parse(bytes));
    }

    /// <summary>
    /// Runs on files of the game when the variable WOS_MODEL_SAMPLES names a folder with <c>.geometry</c> files.
    /// Such files are not part of the repository.
    /// </summary>
    [Fact]
    public void Files_of_the_game_keep_their_bytes()
    {
        string? folder = Environment.GetEnvironmentVariable("WOS_MODEL_SAMPLES");
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        foreach (string path in Directory.EnumerateFiles(folder, "*.geometry"))
        {
            var bytes = File.ReadAllBytes(path);
            Assert.Equal(bytes, GameGeometry.Parse(bytes).ToArray());
        }
        foreach (string path in Directory.EnumerateFiles(folder, "*.visual"))
        {
            var bytes = File.ReadAllBytes(path);
            Assert.Equal(bytes, BwXml.Parse(bytes).ToArray());
            var visual = GameVisual.Parse(bytes);
            string geometryPath = Path.ChangeExtension(path, ".geometry");
            if (!File.Exists(geometryPath)) continue;
            var geometry = GameGeometry.Load(geometryPath);
            foreach (var set in visual.RenderSets)
            {
                Assert.NotNull(geometry.FindVertices(set.Name));
                Assert.NotNull(geometry.FindIndices(set.Name));
            }
        }
    }
}

public class GameVerticesTests
{
    [Fact]
    public void Vertices_are_stored_as_the_game_stores_them()
    {
        var quad = GameGeometryTests.Quad("Q");
        var data = GameVertices.Encode(quad);
        Assert.Equal(4 * 28, data.Length);
        // Second vertex: position (1, 0, 0), normal +Z, texture coordinate (1, 1) stored less one half.
        var vertex = data.AsSpan(28, 28);
        Assert.Equal(1f, BitConverter.ToSingle(vertex));
        Assert.Equal(0f, BitConverter.ToSingle(vertex[8..]));
        Assert.Equal([128, 128, 255, 0], vertex.Slice(12, 4).ToArray());
        Assert.Equal((Half)0.5f, BitConverter.ToHalf(vertex[16..]));
        Assert.Equal((Half)0.5f, BitConverter.ToHalf(vertex[18..]));
        // The tangent runs along rising U (+X here), the binormal towards the top of the image (+Y here).
        Assert.Equal([255, 128, 128, 0], vertex.Slice(20, 4).ToArray());
        Assert.Equal([128, 255, 128, 0], vertex.Slice(24, 4).ToArray());

        Assert.True(GameVertices.TryDecode(data, 28, GameVertices.Format, out var positions, out var normals, out var uvs));
        Assert.Equal(quad.Positions, positions);
        Assert.All(normals, n => Assert.True(Vector3.Distance(n, Vector3.UnitZ) < 0.01f));
        Assert.Equal(quad.Uvs, uvs);
    }

    [Fact]
    public void A_layout_without_position_normal_and_texture_first_is_not_read()
    {
        Assert.False(GameVertices.TryDecode(new byte[56], 28, "set3/xyzuv", out _, out _, out _));
        Assert.False(GameVertices.TryDecode(new byte[57], 28, GameVertices.Format, out _, out _, out _));
        Assert.True(GameVertices.TryDecode(new byte[72], 36, "set3/xyznuviiiwwtbpc", out var positions, out _, out _));
        Assert.Equal(2, positions.Length);
    }

    private static MeshPart ModelQuad(bool normals)
    {
        // As a model file has it: right-handed, counter-clockwise seen from the front, facing +Z.
        var part = new MeshPart(SurfaceKind.Textured) { Name = "Plate" };
        part.AddVertex(0, 0, 3, 0, 1);
        part.AddVertex(1, 0, 3, 1, 1);
        part.AddVertex(1, 1, 3, 1, 0);
        part.AddVertex(0, 1, 3, 0, 0);
        part.Indices.AddRange([0, 1, 2, 0, 2, 3]);
        if (normals) part.Normals.AddRange([0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1]);
        return part;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_model_part_is_mirrored_into_game_coordinates(bool authoredNormals)
    {
        var mesh = Assert.Single(GameVertices.FromPart(ModelQuad(authoredNormals), "Plate", Matrix4x4.Identity));
        Assert.Equal("Plate", mesh.Name);
        // Vertices are numbered in the order the turned triangles use them: corners 0, 2, 1, then 3.
        Assert.Equal([new(0, 0, -3), new(1, 1, -3), new(1, 0, -3), new(0, 1, -3)], mesh.Positions);
        Assert.Equal([new(0, 1), new(1, 0), new(1, 1), new(0, 0)], mesh.Uvs);
        Assert.All(mesh.Normals, n => Assert.Equal(-Vector3.UnitZ, n));
        Assert.Equal([0, 1, 2, 0, 3, 1], mesh.Indices);
        // As in the files of the game: the cross product of the edges of a triangle points along its normals.
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            Vector3 a = mesh.Positions[mesh.Indices[i]], b = mesh.Positions[mesh.Indices[i + 1]], c = mesh.Positions[mesh.Indices[i + 2]];
            Assert.True(Vector3.Dot(Vector3.Cross(b - a, c - a), mesh.Normals[mesh.Indices[i]]) > 0);
        }
    }

    [Fact]
    public void A_model_part_moves_into_the_coordinates_of_its_node()
    {
        var toHost = Matrix4x4.CreateTranslation(0, -2, 10);
        var mesh = Assert.Single(GameVertices.FromPart(ModelQuad(true), "Plate", toHost));
        Assert.Equal(new Vector3(0, -2, 7), mesh.Positions[0]);
    }

    [Fact]
    public void A_large_part_is_cut_into_meshes_the_indices_can_reach()
    {
        var part = new MeshPart(SurfaceKind.Textured);
        const int triangles = 50000;
        for (int i = 0; i < triangles; i++)
        {
            int first = part.AddVertex(i, 0, 0, 0, 0);
            part.AddVertex(i + 1, 0, 0, 1, 0);
            part.AddVertex(i, 1, 0, 0, 1);
            part.Indices.AddRange([first, first + 1, first + 2]);
        }
        var meshes = GameVertices.FromPart(part, "Big", Matrix4x4.Identity);
        Assert.Equal(3, meshes.Count);
        Assert.Equal(["Big", "Big_2", "Big_3"], meshes.Select(m => m.Name));
        Assert.Equal(triangles, meshes.Sum(m => m.TriangleCount));
        Assert.All(meshes, m => Assert.True(m.Positions.Length <= GameVertices.MaxPerMesh && m.TriangleCount <= GameVertices.MaxPerMesh));
        Assert.All(meshes, m => Assert.All(m.Indices, index => Assert.True(index < m.Positions.Length)));
    }
}

public class GameVisualTests
{
    internal const string Visual = """
        <Ship_Bow.visual>
        	<skeleton>
        		<node>
        			<identifier>	Scene Root	</identifier>
        			<transform>
        				<row0>	1.000000 0.000000 0.000000	</row0>
        				<row1>	0.000000 1.000000 0.000000	</row1>
        				<row2>	0.000000 0.000000 1.000000	</row2>
        				<row3>	0.000000 0.000000 0.000000	</row3>
        			</transform>
        			<node>
        				<identifier>	Bow	</identifier>
        				<transform>
        					<row0>	1.000000 0.000000 0.000000	</row0>
        					<row1>	0.000000 1.000000 0.000000	</row1>
        					<row2>	0.000000 0.000000 1.000000	</row2>
        					<row3>	0.000000 2.000000 -10.000000	</row3>
        				</transform>
        			</node>
        		</node>
        	</skeleton>
        	<properties>
        		<underwaterModel>	false	</underwaterModel>
        	</properties>
        	<boundingBox>
        		<min>	-1.000000 -0.500000 2.000000	</min>
        		<max>	1.000000 1.500000 9.000000	</max>
        	</boundingBox>
        	<renderSets>
        		<renderSet>
        			<name>	BowShape	</name>
        			<treatAsWorldSpaceObject>	false	</treatAsWorldSpaceObject>
        			<nodes>
        				<node>	Bow	</node>
        			</nodes>
        			<material>
        				<identifier>	SHIPMAT_Hull	</identifier>
        				<mfm>	PnFMods/Mod/Ship/ship/Ship.mfm	</mfm>
        			</material>
        		</renderSet>
        		<renderSet>
        			<name>	Bow_lod1Shape	</name>
        			<treatAsWorldSpaceObject>	false	</treatAsWorldSpaceObject>
        			<nodes>
        				<node>	Bow	</node>
        			</nodes>
        			<material>
        				<identifier>	SHIPMAT_Hull	</identifier>
        				<mfm>	PnFMods/Mod/Ship/ship/Ship.mfm	</mfm>
        			</material>
        		</renderSet>
        		<renderSet>
        			<name>	Bow_DeckHouseShape	</name>
        			<treatAsWorldSpaceObject>	false	</treatAsWorldSpaceObject>
        			<nodes>
        				<node>	Bow	</node>
        			</nodes>
        			<material>
        				<identifier>	SHIPMAT_DeckHouse	</identifier>
        				<mfm>	PnFMods/Mod/Ship/ship/Ship_DeckHouse.mfm	</mfm>
        			</material>
        		</renderSet>
        	</renderSets>
        	<lods>
        		<lod>
        			<extent>	8.000000	</extent>
        			<castsShadow>	true	</castsShadow>
        			<renderSets>
        				<renderSet>	BowShape	</renderSet>
        				<renderSet>	Bow_DeckHouseShape	</renderSet>
        			</renderSets>
        		</lod>
        		<lod>
        			<extent>	400.000000	</extent>
        			<castsShadow>	false	</castsShadow>
        			<renderSets>
        				<renderSet>	Bow_lod1Shape	</renderSet>
        			</renderSets>
        		</lod>
        		<lod>
        			<extent>	900.000000	</extent>
        			<castsShadow>	false	</castsShadow>
        			<renderSets />
        		</lod>
        	</lods>
        </Ship_Bow.visual>

        """;

    internal static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n"));

    [Theory]
    [InlineData("\n", false)]
    [InlineData("\r\n", false)]
    [InlineData("\n", true)]
    public void A_file_that_is_not_changed_keeps_its_bytes(string newLine, bool mark)
    {
        var bytes = Encoding.UTF8.GetBytes(Visual.ReplaceLineEndings(newLine));
        if (mark) bytes = [0xEF, 0xBB, 0xBF, .. bytes];
        Assert.Equal(bytes, BwXml.Parse(bytes).ToArray());
        Assert.Equal(bytes, GameVisual.Parse(bytes).ToArray());
    }

    [Fact]
    public void A_value_with_child_elements_is_kept()
    {
        var bytes = Bytes("<a.mfm>\n\t<property>\tdiffuseMap\n\t\t<Texture>\tx/y_a.dds\t</Texture>\n\t</property>\n\t<empty />\n</a.mfm>");
        var document = BwXml.Parse(bytes);
        Assert.Equal("diffuseMap", document.Root.Child("property")!.Text);
        Assert.Equal("x/y_a.dds", document.Root.Child("property")!.ChildText("Texture"));
        Assert.Equal(bytes, document.ToArray());
    }

    [Theory]
    [InlineData("<a>\n\t<b>\t1\t</c>\n</a>")]
    [InlineData("<a>\n\t<b>")]
    [InlineData("no elements")]
    public void A_broken_file_is_refused(string text)
    {
        Assert.Throws<InvalidDataException>(() => BwXml.Parse(Bytes(text)));
    }

    [Theory]
    [InlineData("BowShape", "Bow")]
    [InlineData("Bow_lod1Shape", "Bow")]
    [InlineData("Bow_crack_MidFront_lodShape2", "Bow_crack_MidFront")]
    [InlineData("Radar_lodShape1", "Radar")]
    [InlineData("Full_DeckHouse_lod4Shape", "Full_DeckHouse")]
    [InlineData("Mast_lod2", "Mast")]
    [InlineData("Shape", "Shape")]
    public void Render_sets_of_one_part_share_its_name(string renderSet, string part)
    {
        Assert.Equal(part, GameVisual.PartName(renderSet));
    }

    [Fact]
    public void The_file_lists_render_sets_levels_and_nodes()
    {
        var visual = GameVisual.Parse(Bytes(Visual));
        Assert.Equal(["BowShape", "Bow_lod1Shape", "Bow_DeckHouseShape"], visual.RenderSets.Select(r => r.Name));
        Assert.Equal("SHIPMAT_DeckHouse", visual.RenderSets[2].MaterialIdentifier);
        Assert.Equal("PnFMods/Mod/Ship/ship/Ship_DeckHouse.mfm", visual.RenderSets[2].Mfm);
        Assert.Equal(["Bow"], visual.RenderSets[0].Nodes);
        Assert.Equal(3, visual.Lods.Count);
        Assert.Equal(["BowShape", "Bow_DeckHouseShape"], visual.Lods[0].RenderSets);
        Assert.Empty(visual.Lods[2].RenderSets);
        Assert.Equal((new Vector3(-1, -0.5f, 2), new Vector3(1, 1.5f, 9)), visual.Bounds);
        var nodes = visual.NodeTransforms();
        Assert.Equal(new Vector3(0, 2, -10), nodes["Bow"].Translation);
        Assert.True(nodes["Scene Root"].IsIdentity);
    }

    [Fact]
    public void A_part_is_removed_at_every_level()
    {
        var visual = GameVisual.Parse(Bytes(Visual));
        Assert.Equal(2, visual.RemoveRenderSets(name => GameVisual.PartName(name) == "Bow"));
        Assert.Equal(["Bow_DeckHouseShape"], visual.RenderSets.Select(r => r.Name));
        Assert.Equal(["Bow_DeckHouseShape"], visual.Lods[0].RenderSets);
        Assert.Empty(visual.Lods[1].RenderSets);
        string text = Encoding.UTF8.GetString(visual.ToArray());
        Assert.DoesNotContain("BowShape", text);
        Assert.Contains("\t\t\t<renderSets />\n", text);
    }

    [Fact]
    public void An_added_render_set_shows_at_every_level()
    {
        var visual = GameVisual.Parse(Bytes(Visual));
        visual.AddRenderSet("WoS_FigureShape", "Bow", "SHIPMAT_Hull", "PnFMods/Mod/Ship/ship/wos_figure.mfm");
        Assert.Equal("WoS_FigureShape", visual.RenderSets[^1].Name);
        Assert.All(visual.Lods, lod => Assert.Contains("WoS_FigureShape", lod.RenderSets));
        Assert.Throws<InvalidOperationException>(() => visual.AddRenderSet("WoS_FigureShape", "Bow", "x", "y"));

        var again = GameVisual.Parse(visual.ToArray());
        Assert.Equal(visual.RenderSets, again.RenderSets, (a, b) => a.Name == b.Name && a.Mfm == b.Mfm && a.Nodes.SequenceEqual(b.Nodes));
        string text = Encoding.UTF8.GetString(visual.ToArray());
        Assert.Contains("\t\t\t<name>\tWoS_FigureShape\t</name>\n\t\t\t<treatAsWorldSpaceObject>\tfalse\t</treatAsWorldSpaceObject>\n\t\t\t<nodes>\n\t\t\t\t<node>\tBow\t</node>\n", text);
    }

    [Fact]
    public void The_bounding_box_grows_in_the_number_format_of_the_file()
    {
        var visual = GameVisual.Parse(Bytes(Visual));
        visual.Include(new Vector3(-2, 0, 3), new Vector3(0.5f, 4.25f, 8));
        Assert.Equal((new Vector3(-2, -0.5f, 2), new Vector3(1, 4.25f, 9)), visual.Bounds);
        Assert.Contains("<min>\t-2.000000 -0.500000 2.000000\t</min>", Encoding.UTF8.GetString(visual.ToArray()));

        var four = GameVisual.Parse(Bytes(Visual.Replace("000000", "0000")));
        four.Include(new Vector3(-2, 0, 3), new Vector3(0, 0, 3));
        Assert.Contains("<min>\t-2.0000 -0.5000 2.0000\t</min>", Encoding.UTF8.GetString(four.ToArray()));
    }
}

public sealed class ModelModTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "wos-modelmod-" + Guid.NewGuid().ToString("N"));
    private string ResMods => Path.Combine(_temp, "res_mods");
    private string ModRoot => Path.Combine(ResMods, "PnFMods", "Mod");
    private string ShipFolder => Path.Combine(ModRoot, "Ship", "ship");
    private string BowVisual => Path.Combine(ShipFolder, "Ship_Bow.visual");
    private string BowGeometry => Path.Combine(ShipFolder, "Ship_Bow.geometry");
    private const string BowKey = "Ship/ship/Ship_Bow";

    private const string Mfm = """
        <Ship.mfm>
        	<fx>	shaders/std_effects/PBS_ship.fx	</fx>
        	<property>	diffuseMap
        		<Texture>	PnFMods/Mod/Ship/ship/Ship_a.dds	</Texture>
        	</property>
        	<property>	normalMap
        		<Texture>	PnFMods/Mod/Ship/ship/Ship_n.dds	</Texture>
        	</property>
        	<property>	metallicGlossMap
        		<Texture>	PnFMods/Mod/Ship/ship/Ship_mg.dds	</Texture>
        	</property>
        	<property>	ambientOcclusionMap
        		<Texture>	PnFMods/Mod/Ship/ship/Ship_ao.dds	</Texture>
        	</property>
        </Ship.mfm>

        """;

    public ModelModTests()
    {
        Directory.CreateDirectory(ShipFolder);
        File.WriteAllBytes(BowVisual, GameVisualTests.Bytes(GameVisualTests.Visual));
        File.WriteAllBytes(BowGeometry, Geometry("BowShape", "Bow_lod1Shape", "Bow_DeckHouseShape"));
        // The stern: the same model with other names, behind the middle of the ship.
        string stern = GameVisualTests.Visual.Replace("Bow", "Stern")
            .Replace("-1.000000 -0.500000 2.000000", "-1.000000 -0.500000 -9.000000")
            .Replace("1.000000 1.500000 9.000000", "1.000000 1.500000 -2.000000");
        File.WriteAllBytes(Path.Combine(ShipFolder, "Ship_Stern.visual"), GameVisualTests.Bytes(stern));
        File.WriteAllBytes(Path.Combine(ShipFolder, "Ship_Stern.geometry"), Geometry("SternShape", "Stern_lod1Shape", "Stern_DeckHouseShape"));
        File.WriteAllBytes(Path.Combine(ShipFolder, "Ship.mfm"), GameVisualTests.Bytes(Mfm));
        File.WriteAllBytes(Path.Combine(ShipFolder, "Ship_n.dds"), Dds.Encode(Solid(40, 120, 130), DdsFormat.Bgra8, mipmaps: false));
        File.WriteAllBytes(Path.Combine(ShipFolder, "Ship_mg.dds"), Dds.Encode(Solid(16, 200, 88), DdsFormat.Bgra8, mipmaps: false));
        // A gun without a geometry file: listed, but it cannot take a part.
        Directory.CreateDirectory(Path.Combine(ModRoot, "Ship", "gun"));
        File.WriteAllBytes(Path.Combine(ModRoot, "Ship", "gun", "Gun.visual"), GameVisualTests.Bytes(GameVisualTests.Visual));
    }

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch (IOException) { }
    }

    private static byte[] Geometry(params string[] renderSets)
    {
        var geometry = new GameGeometry();
        for (int i = 0; i < renderSets.Length; i++)
        {
            // The first mesh has the most triangles, so it is the one that names the node for added parts.
            var quad = GameGeometryTests.Quad(renderSets[i], i);
            ushort[] indices = i == 0 ? [.. quad.Indices, .. quad.Indices] : quad.Indices;
            geometry.AddMesh(renderSets[i], GameVertices.Encode(quad), quad.Positions.Length, indices);
        }
        return geometry.ToArray();
    }

    private static PixelBuffer Solid(byte blue, byte green, byte red)
    {
        var image = new PixelBuffer(8, 8);
        for (int i = 0; i < image.Data.Length; i += 4)
        {
            image.Data[i] = blue; image.Data[i + 1] = green; image.Data[i + 2] = red; image.Data[i + 3] = 255;
        }
        return image;
    }

    /// <summary>A plate across the ship in model file coordinates, where the bow is at -Z.</summary>
    private string Plate(string name = "plate.obj", float z = -5)
    {
        string path = Path.Combine(_temp, name);
        string at = z.ToString(System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllText(path, $"v -0.5 1 {at}\nv 0.5 1 {at}\nv 0.5 2 {at}\nv -0.5 2 {at}\nvt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nf 1/1 2/2 3/3 4/4\n");
        return path;
    }

    private string Triangle()
    {
        string path = Path.Combine(_temp, "tri angle.glb");
        File.WriteAllBytes(path, GltfLoaderTests.BuildGlb(GltfLoaderTests.TriangleJson, GltfLoaderTests.TriangleBin()));
        return path;
    }

    private static PixelBuffer? Decode(byte[] _) => Solid(0, 0, 255);

    [Fact]
    public void A_mod_opens_from_its_folder_a_ship_folder_or_a_folder_of_models()
    {
        foreach (string folder in (string[])[ModRoot, Path.Combine(ModRoot, "Ship"), ShipFolder])
        {
            var mod = ModelMod.Open(folder);
            Assert.Equal(ModRoot, mod.Root);
            Assert.Equal(["Ship"], mod.Ships);
            Assert.Equal(["Ship/gun/Gun", BowKey, "Ship/ship/Ship_Stern"], mod.Models.Select(m => m.Key));
            Assert.Equal(ResMods, mod.ResMods);
            Assert.False(mod.HasMainScript);
        }
    }

    [Fact]
    public void A_folder_of_mods_opens_its_only_mod()
    {
        string mods = Path.Combine(ResMods, "PnFMods");
        Assert.Equal(ModRoot, ModelMod.Open(mods).Root);

        string second = Path.Combine(mods, "Other", "Ship", "ship");
        Directory.CreateDirectory(second);
        File.Copy(BowVisual, Path.Combine(second, "Ship_Bow.visual"));
        Assert.Throws<InvalidDataException>(() => ModelMod.Open(mods));
    }

    [Fact]
    public void A_folder_without_models_is_refused()
    {
        string empty = Path.Combine(_temp, "empty");
        Directory.CreateDirectory(empty);
        Assert.Throws<InvalidDataException>(() => ModelMod.Open(empty));
        Assert.Throws<DirectoryNotFoundException>(() => ModelMod.Open(Path.Combine(_temp, "missing")));
    }

    [Fact]
    public void A_model_lists_its_parts_and_where_added_parts_go()
    {
        var mod = ModelMod.Open(ModRoot);
        var bow = mod.Models.Single(m => m.Key == BowKey);
        Assert.Equal("Ship_Bow", bow.Name);
        Assert.True(bow.IsHull);
        Assert.Equal(["Bow", "Bow_DeckHouse"], bow.Parts.Select(p => p.Name));
        Assert.Equal(["BowShape", "Bow_lod1Shape"], bow.Parts[0].RenderSets);
        Assert.Equal(4, bow.Parts[0].Triangles);
        Assert.Equal(2, bow.Parts[1].Triangles);
        Assert.False(bow.Parts[0].Skinned);
        Assert.Equal("PnFMods/Mod/Ship/ship/Ship_DeckHouse.mfm", bow.Parts[1].Material.Mfm);
        Assert.True(bow.CanHost);
        Assert.Equal("Bow", bow.HostNode);
        Assert.Equal(new ModMaterial("SHIPMAT_Hull", "PnFMods/Mod/Ship/ship/Ship.mfm"), bow.HostMaterial);
        Assert.Equal(2, bow.Materials.Count);
        Assert.Equal(0, bow.MissingMeshes);

        var gun = mod.Models.Single(m => m.Key == "Ship/gun/Gun");
        Assert.False(gun.IsHull);
        Assert.False(gun.CanHost);
        Assert.Equal(-1, gun.Parts[0].Triangles);
    }

    [Fact]
    public void A_part_goes_on_the_hull_model_it_lies_in()
    {
        var mod = ModelMod.Open(ModRoot);
        Assert.Equal(BowKey, mod.HostFor(new Vector3(0, 1, 5))!.Key);
        Assert.Equal("Ship/ship/Ship_Stern", mod.HostFor(new Vector3(0, 1, -5))!.Key);
        // Between the two, the nearer one.
        Assert.Equal(BowKey, mod.HostFor(new Vector3(0, 1, 0.5f))!.Key);
        Assert.Equal("Ship/ship/Ship_Stern", mod.HostFor(new Vector3(0, 1, -0.5f))!.Key);
    }

    [Fact]
    public void A_write_without_changes_adds_the_scripts_and_keeps_the_models()
    {
        byte[] visual = File.ReadAllBytes(BowVisual), geometry = File.ReadAllBytes(BowGeometry);
        var mod = ModelMod.Open(ModRoot);
        var result = mod.Apply(new ModelModEdits(), Decode);

        Assert.Equal("API_VERSION = 'API_v1.0'\n\ncontentSdk.registerShipMod('Ship')\n", File.ReadAllText(Path.Combine(ModRoot, "Main.py")));
        Assert.Empty(File.ReadAllBytes(Path.Combine(ResMods, "PnFModsLoader.py")));
        Assert.True(mod.HasMainScript);
        Assert.Equal(0, result.ChangedFiles);
        Assert.Equal(visual, File.ReadAllBytes(BowVisual));
        Assert.Equal(geometry, File.ReadAllBytes(BowGeometry));
        Assert.False(Directory.Exists(Path.Combine(ModRoot, ModelMod.WorkFolder)));
    }

    [Fact]
    public void Scripts_that_exist_are_left_alone()
    {
        File.WriteAllText(Path.Combine(ModRoot, "Main.py"), "# mine\n");
        File.WriteAllText(Path.Combine(ResMods, "PnFModsLoader.py"), "# loader\n");
        ModelMod.Open(ModRoot).Apply(new ModelModEdits(), Decode);
        Assert.Equal("# mine\n", File.ReadAllText(Path.Combine(ModRoot, "Main.py")));
        Assert.Equal("# loader\n", File.ReadAllText(Path.Combine(ResMods, "PnFModsLoader.py")));
    }

    [Fact]
    public void A_hidden_part_leaves_the_description_and_comes_back_on_restore()
    {
        byte[] visual = File.ReadAllBytes(BowVisual), geometry = File.ReadAllBytes(BowGeometry);
        var mod = ModelMod.Open(ModRoot);
        var edits = new ModelModEdits { Hidden = [ModelModEdits.HiddenKey(BowKey, "Bow_DeckHouse")] };
        var result = mod.Apply(edits, Decode);

        Assert.Equal(1, result.HiddenRenderSets);
        Assert.Equal(1, result.ChangedFiles);
        var written = GameVisual.Load(BowVisual);
        Assert.Equal(["BowShape", "Bow_lod1Shape"], written.RenderSets.Select(r => r.Name));
        Assert.Equal(["BowShape"], written.Lods[0].RenderSets);
        Assert.Equal(geometry, File.ReadAllBytes(BowGeometry));
        Assert.Equal(visual, File.ReadAllBytes(Path.Combine(ModRoot, ModelMod.WorkFolder, "original", "Ship", "ship", "Ship_Bow.visual")));

        // The list of parts is that of the game's file, so the hidden part can be shown again.
        var reopened = ModelMod.Open(ModRoot);
        Assert.Equal(["Bow", "Bow_DeckHouse"], reopened.Models.Single(m => m.Key == BowKey).Parts.Select(p => p.Name));
        Assert.Equal(edits.Hidden, reopened.LoadEdits().Hidden);
        Assert.Equal(3, reopened.Models.Count);

        reopened.Restore();
        Assert.Equal(visual, File.ReadAllBytes(BowVisual));
        Assert.False(Directory.Exists(Path.Combine(ModRoot, ModelMod.WorkFolder)));
        Assert.Empty(reopened.LoadEdits().Hidden);
    }

    [Fact]
    public void An_added_part_becomes_a_mesh_of_the_model_it_lies_in()
    {
        byte[] visual = File.ReadAllBytes(BowVisual), geometry = File.ReadAllBytes(BowGeometry);
        var mod = ModelMod.Open(ModRoot);
        var edits = new ModelModEdits { Parts = [new AddedPart { File = Plate() }] };
        var result = mod.Apply(edits, Decode);

        Assert.Equal(1, result.AddedMeshes);
        Assert.Equal(2, result.AddedTriangles);
        Assert.Equal(2, result.ChangedFiles);

        var written = GameVisual.Load(BowVisual);
        var set = written.RenderSets[^1];
        Assert.Equal("WoS_plate_1Shape", set.Name);
        Assert.Equal(["Bow"], set.Nodes);
        Assert.Equal("SHIPMAT_Hull", set.MaterialIdentifier);
        Assert.Equal("PnFMods/Mod/Ship/ship/Ship.mfm", set.Mfm);
        Assert.All(written.Lods, lod => Assert.Contains("WoS_plate_1Shape", lod.RenderSets));
        Assert.Equal(new Vector3(1, 2, 9), written.Bounds!.Value.Max);
        Assert.Equal(new Vector3(-1, -0.5f, 2), written.Bounds!.Value.Min);

        var read = GameGeometry.Load(BowGeometry);
        Assert.Equal(4, read.VertexBuffers.Count);
        var (data, stride, format) = read.ReadVertices("WoS_plate_1Shape")!.Value;
        Assert.True(GameVertices.TryDecode(data, stride, format, out var positions, out var normals, out _));
        // The file has the bow at -Z and the game at +Z; the node of the bow lies at (0, 2, -10) in the model.
        Assert.Equal(new Vector3(-0.5f, -1, 15), positions[0]);
        Assert.All(positions, p => Assert.Equal(15, p.Z));
        // The plate was drawn counter-clockwise as seen from the stern, so it faces the stern.
        Assert.All(normals, n => Assert.True(n.Z < -0.99f));
        var indices = read.ReadIndices("WoS_plate_1Shape")!;
        var face = Vector3.Cross(positions[indices[1]] - positions[indices[0]], positions[indices[2]] - positions[indices[0]]);
        Assert.True(Vector3.Dot(Vector3.Normalize(face), normals[0]) > 0.99f);
        // The meshes of the game keep their bytes.
        Assert.Equal(GameGeometry.Parse(geometry).ReadVertices("BowShape")!.Value.Data, read.ReadVertices("BowShape")!.Value.Data);

        // A second write starts from the game's files, not from the first write.
        byte[] first = File.ReadAllBytes(BowGeometry), firstVisual = File.ReadAllBytes(BowVisual);
        ModelMod.Open(ModRoot).Apply(edits, Decode);
        Assert.Equal(first, File.ReadAllBytes(BowGeometry));
        Assert.Equal(firstVisual, File.ReadAllBytes(BowVisual));

        ModelMod.Open(ModRoot).Restore();
        Assert.Equal(visual, File.ReadAllBytes(BowVisual));
        Assert.Equal(geometry, File.ReadAllBytes(BowGeometry));
    }

    [Fact]
    public void A_part_goes_on_the_chosen_model_or_the_one_it_lies_in()
    {
        var mod = ModelMod.Open(ModRoot);
        mod.Apply(new ModelModEdits { Parts = [new AddedPart { File = Plate("aft.obj", 5) }, new AddedPart { File = Plate("moved.obj", 5), Host = BowKey }] }, Decode);
        Assert.NotNull(GameGeometry.Load(Path.Combine(ShipFolder, "Ship_Stern.geometry")).FindVertices("WoS_aft_1Shape"));
        var bow = GameGeometry.Load(BowGeometry);
        Assert.Null(bow.FindVertices("WoS_aft_1Shape"));
        Assert.NotNull(bow.FindVertices("WoS_moved_1Shape"));
    }

    [Fact]
    public void A_part_with_an_image_gets_a_material_of_its_own()
    {
        var before = Directory.EnumerateFiles(ModRoot, "*", SearchOption.AllDirectories).Order().ToList();
        var mod = ModelMod.Open(ModRoot);
        var edits = new ModelModEdits { Parts = [new AddedPart { File = Triangle(), Host = BowKey, Texture = PartTexture.Own }] };
        mod.Apply(edits, Decode);

        var set = GameVisual.Load(BowVisual).RenderSets[^1];
        Assert.Equal("WoS_tri_angle_1Shape", set.Name);
        Assert.Equal("SHIPMAT_Hull", set.MaterialIdentifier);
        Assert.Equal("PnFMods/Mod/Ship/ship/wos_tri_angle_1.mfm", set.Mfm);

        var material = BwXml.Load(Path.Combine(ShipFolder, "wos_tri_angle_1.mfm"));
        Assert.Equal("wos_tri_angle_1.mfm", material.Root.Name);
        Assert.Equal("shaders/std_effects/PBS_ship.fx", material.Root.ChildText("fx"));
        string Texture(string property) => material.Root.All("property").Single(p => p.Text == property).ChildText("Texture");
        Assert.Equal("PnFMods/Mod/Ship/ship/wos_tri_angle_1_a.dds", Texture("diffuseMap"));
        Assert.Equal("PnFMods/Mod/Ship/ship/wos_tri_angle_1_n.dds", Texture("normalMap"));
        Assert.Equal("PnFMods/Mod/Ship/ship/wos_tri_angle_1_mg.dds", Texture("metallicGlossMap"));
        Assert.Equal("PnFMods/Mod/Ship/ship/wos_tri_angle_1_ao.dds", Texture("ambientOcclusionMap"));

        static (int B, int G, int R) Pixel(string path) { var image = Dds.Decode(File.ReadAllBytes(path)); return (image.Data[0], image.Data[1], image.Data[2]); }
        static void Near((int B, int G, int R) expected, (int B, int G, int R) actual)
        {
            Assert.InRange(actual.B, expected.B - 5, expected.B + 5);
            Assert.InRange(actual.G, expected.G - 5, expected.G + 5);
            Assert.InRange(actual.R, expected.R - 5, expected.R + 5);
        }
        Near((0, 0, 255), Pixel(Path.Combine(ShipFolder, "wos_tri_angle_1_a.dds")));
        // Level: the relief of the ship's normal map does not show on the part.
        Near((255, 128, 128), Pixel(Path.Combine(ShipFolder, "wos_tri_angle_1_n.dds")));
        Near((16, 200, 88), Pixel(Path.Combine(ShipFolder, "wos_tri_angle_1_mg.dds")));
        Near((255, 255, 255), Pixel(Path.Combine(ShipFolder, "wos_tri_angle_1_ao.dds")));
        Assert.Equal(5, mod.LoadEdits().Created.Count);

        // With the material of the ship, no file is written for the part.
        mod.Apply(new ModelModEdits { Parts = [new AddedPart { File = Triangle(), Host = BowKey, Texture = PartTexture.Ship, Material = "PnFMods/Mod/Ship/ship/Ship_DeckHouse.mfm" }] }, Decode);
        Assert.False(File.Exists(Path.Combine(ShipFolder, "wos_tri_angle_1.mfm")));
        set = GameVisual.Load(BowVisual).RenderSets[^1];
        Assert.Equal("SHIPMAT_DeckHouse", set.MaterialIdentifier);
        Assert.Equal("PnFMods/Mod/Ship/ship/Ship_DeckHouse.mfm", set.Mfm);

        mod.Restore();
        var after = Directory.EnumerateFiles(ModRoot, "*", SearchOption.AllDirectories).Order().ToList();
        Assert.Equal(before.Append(Path.Combine(ModRoot, "Main.py")).Order(), after);
    }

    [Fact]
    public void The_maps_of_a_part_file_become_the_maps_of_its_material()
    {
        // The triangle with a normal map and a metal-roughness map: every image decodes to the same colour.
        string json = GltfLoaderTests.TriangleJson
            .Replace("\"baseColorTexture\": { \"index\": 0 }", "\"baseColorTexture\": { \"index\": 0 }, \"metallicRoughnessTexture\": { \"index\": 0 }")
            .Replace("\"alphaMode\": \"MASK\",", "\"alphaMode\": \"MASK\", \"normalTexture\": { \"index\": 0 },");
        Assert.Contains("normalTexture", json);
        Assert.Contains("metallicRoughnessTexture", json);
        string file = Path.Combine(_temp, "mapped.glb");
        File.WriteAllBytes(file, GltfLoaderTests.BuildGlb(json, GltfLoaderTests.TriangleBin()));

        ModelMod.Open(ModRoot).Apply(new ModelModEdits { Parts = [new AddedPart { File = file, Host = BowKey }] }, _ => Solid(255, 64, 8));

        (int B, int G, int R) Pixel(string suffix)
        {
            var image = Dds.Decode(File.ReadAllBytes(Path.Combine(ShipFolder, "wos_mapped_1" + suffix + ".dds")));
            return (image.Data[0], image.Data[1], image.Data[2]);
        }
        static void Near((int B, int G, int R) expected, (int B, int G, int R) actual)
        {
            Assert.InRange(actual.B, expected.B - 5, expected.B + 5);
            Assert.InRange(actual.G, expected.G - 5, expected.G + 5);
            Assert.InRange(actual.R, expected.R - 5, expected.R + 5);
        }
        Near((255, 64, 8), Pixel("_n"));
        // Metal is blue times the factor 0.25, gloss is one less green times the factor 0.5, and the mask is the ship's.
        Near((16, 64, 223), Pixel("_mg"));
    }

    [Fact]
    public void A_part_file_that_cannot_be_read_leaves_the_last_write()
    {
        var mod = ModelMod.Open(ModRoot);
        mod.Apply(new ModelModEdits { Hidden = [ModelModEdits.HiddenKey(BowKey, "Bow_DeckHouse")] }, Decode);
        byte[] written = File.ReadAllBytes(BowVisual);

        string bad = Path.Combine(_temp, "bad.glb");
        File.WriteAllText(bad, "not a model");
        Assert.ThrowsAny<Exception>(() => mod.Apply(new ModelModEdits { Parts = [new AddedPart { File = bad }] }, Decode));
        Assert.Throws<FileNotFoundException>(() => mod.Apply(new ModelModEdits { Parts = [new AddedPart { File = Path.Combine(_temp, "none.obj") }] }, Decode));
        Assert.Throws<InvalidDataException>(() => mod.Apply(new ModelModEdits { Parts = [new AddedPart { File = BowVisual }] }, Decode));

        Assert.Equal(written, File.ReadAllBytes(BowVisual));
        Assert.Single(mod.LoadEdits().Hidden);
    }

    [Fact]
    public void A_part_without_triangles_puts_the_game_files_back()
    {
        byte[] visual = File.ReadAllBytes(BowVisual), geometry = File.ReadAllBytes(BowGeometry);
        string empty = Path.Combine(_temp, "empty.obj");
        File.WriteAllText(empty, "v 0 0 0\nv 1 0 0\nv 0 1 0\n");
        var mod = ModelMod.Open(ModRoot);
        Assert.Throws<InvalidDataException>(() => mod.Apply(new ModelModEdits { Parts = [new AddedPart { File = Plate() }, new AddedPart { File = empty, Host = BowKey }] }, Decode));
        Assert.Equal(visual, File.ReadAllBytes(BowVisual));
        Assert.Equal(geometry, File.ReadAllBytes(BowGeometry));
        Assert.False(Directory.Exists(Path.Combine(ModRoot, ModelMod.WorkFolder)));
    }

    /// <summary>
    /// With <c>WOS_MODEL_SAMPLES</c> set to a folder of files of the game, a part is added to each hull model in
    /// it. Such files are not part of the repository.
    /// </summary>
    [Fact]
    public void A_part_goes_on_a_model_of_the_game()
    {
        string? folder = Environment.GetEnvironmentVariable("WOS_MODEL_SAMPLES");
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        string ship = Path.Combine(_temp, "PnFMods", "Sample", "Ship", "ship");
        Directory.CreateDirectory(ship);
        foreach (string path in Directory.EnumerateFiles(folder)) File.Copy(path, Path.Combine(ship, Path.GetFileName(path)));

        var mod = ModelMod.Open(Path.Combine(_temp, "PnFMods", "Sample"));
        foreach (var model in mod.Models.Where(m => m.CanHost).ToList())
        {
            byte[] geometry = File.ReadAllBytes(model.GeometryPath!), visual = File.ReadAllBytes(model.VisualPath);
            var before = GameGeometry.Parse(geometry);
            var sets = GameVisual.Parse(visual).RenderSets;
            var first = model.Parts[0];
            mod.Apply(new ModelModEdits
            {
                Hidden = [ModelModEdits.HiddenKey(model.Key, model.Parts[^1].Name)],
                Parts = [new AddedPart { File = Plate(), Host = model.Key }],
            }, Decode);

            var after = GameGeometry.Load(model.GeometryPath!);
            Assert.Equal(before.VertexBuffers.Count + 1, after.VertexBuffers.Count);
            Assert.Equal(before.CollisionModels.Select(c => c.Data), after.CollisionModels.Select(c => c.Data));
            Assert.Equal(before.ArmorModels.Select(c => c.Data), after.ArmorModels.Select(c => c.Data));
            foreach (var set in sets)
            {
                Assert.Equal(before.ReadVertices(set.Name)!.Value.Data, after.ReadVertices(set.Name)!.Value.Data);
                Assert.Equal(before.ReadIndices(set.Name), after.ReadIndices(set.Name));
            }
            var written = GameVisual.Load(model.VisualPath);
            Assert.Contains(written.RenderSets, r => r.Name == "WoS_plate_1Shape" && r.Mfm == model.HostMaterial!.Mfm);
            Assert.DoesNotContain(written.RenderSets, r => GameVisual.PartName(r.Name) == model.Parts[^1].Name);
            Assert.NotNull(after.ReadIndices("WoS_plate_1Shape"));

            mod.Restore();
            Assert.Equal(geometry, File.ReadAllBytes(model.GeometryPath!));
            Assert.Equal(visual, File.ReadAllBytes(model.VisualPath));
        }
        Assert.Contains(mod.Models, m => m.CanHost);
    }

    private static Vector3 Position(MeshPart part, int index) =>
        new(part.Positions[index * 3], part.Positions[index * 3 + 1], part.Positions[index * 3 + 2]);

    private static Vector3 Normal(MeshPart part, int index) =>
        new(part.Normals[index * 3], part.Normals[index * 3 + 1], part.Normals[index * 3 + 2]);

    [Fact]
    public void A_preview_shows_the_hull_models_together_in_the_coordinates_of_a_model_file()
    {
        var mod = ModelMod.Open(ModRoot);
        var preview = mod.Preview(BowKey, new ModelModEdits(), Decode);

        Assert.Equal([BowKey, "Ship/ship/Ship_Stern"], preview.Models);
        Assert.Equal(["Bow", "Bow_DeckHouse", "Stern", "Stern_DeckHouse"], preview.Parts.Select(p => p.Part));
        Assert.Equal(preview.Parts.Select(p => p.Mesh), preview.Model.Parts);
        Assert.All(preview.Parts, p => Assert.False(p.Added));
        Assert.Empty(preview.Notes);
        Assert.True(preview.Model.HasAuthoredUvs);

        // The most detailed level: the bow has two squares there and one at the next level.
        var bow = preview.Find(BowKey, "Bow")!;
        Assert.Equal(4, bow.TriangleCount);
        Assert.Equal("Ship_Bow", bow.NodePath);
        // The square lies at the origin of its node, which is at (0, 2, -10) in the model. The game has the bow
        // at +Z and a model file at -Z.
        Assert.Equal(new Vector3(0, 2, 10), Position(bow, 0));
        Assert.Equal(new Vector3(1, 3, 10), Position(bow, 2));
        Assert.All(Enumerable.Range(0, 4), i => Assert.True(Normal(bow, i).Z < -0.99f));
        // Every triangle is turned around, so it still faces the way its normal points.
        Assert.Equal([0, 2, 1, 0, 3, 2], bow.Indices.Take(6));
        var face = Vector3.Cross(Position(bow, bow.Indices[1]) - Position(bow, bow.Indices[0]), Position(bow, bow.Indices[2]) - Position(bow, bow.Indices[0]));
        Assert.True(Vector3.Dot(Vector3.Normalize(face), Normal(bow, 0)) > 0.99f);
        Assert.Equal([0f, 1f], bow.Uvs.Take(2));

        // The same models whichever hull model is asked for.
        Assert.Equal(preview.Models, mod.Preview("Ship/ship/Ship_Stern", new ModelModEdits(), Decode).Models);
        Assert.Empty(mod.Preview("Ship/ship/Missing", new ModelModEdits(), Decode).Model.Parts);
    }

    [Fact]
    public void A_hidden_part_stays_in_the_preview_and_is_marked_hidden()
    {
        var mod = ModelMod.Open(ModRoot);
        var edits = new ModelModEdits { Hidden = [ModelModEdits.HiddenKey(BowKey, "Bow_DeckHouse")] };
        var preview = mod.Preview(BowKey, edits, Decode);
        Assert.Equal(4, preview.Parts.Count);
        Assert.True(preview.Find(BowKey, "Bow_DeckHouse")!.Hidden);
        Assert.False(preview.Find(BowKey, "Bow")!.Hidden);
        Assert.Equal(12, preview.Model.TriangleCount);
        Assert.Equal(10, preview.Model.VisibleTriangleCount);
        Assert.Null(preview.Find(BowKey, "Missing"));
    }

    [Fact]
    public void A_preview_shows_a_part_file_where_a_write_puts_it()
    {
        var mod = ModelMod.Open(ModRoot);
        var edits = new ModelModEdits { Parts = [new AddedPart { File = Plate(), Texture = PartTexture.Ship }] };
        var preview = mod.Preview(BowKey, edits, Decode);

        var added = Assert.Single(preview.Parts, p => p.Added);
        Assert.Equal(BowKey, added.ModelKey);
        Assert.Null(added.Part);
        Assert.Equal("plate 1", added.Mesh.Name);
        // The place of the plate in its file: it went into the coordinates of the node and back.
        Assert.Equal(2, added.Mesh.TriangleCount);
        Assert.Equal([new Vector3(-0.5f, 1, -5), new Vector3(-0.5f, 2, -5), new Vector3(0.5f, 1, -5), new Vector3(0.5f, 2, -5)],
            Enumerable.Range(0, 4).Select(i => Position(added.Mesh, i)).OrderBy(p => p.X).ThenBy(p => p.Y));
        // Drawn counter-clockwise as seen from the stern, so it faces the stern, which is at +Z in a model file.
        Assert.All(Enumerable.Range(0, 4), i => Assert.True(Normal(added.Mesh, i).Z > 0.99f));
        var corners = added.Mesh.Indices.Take(3).Select(i => Position(added.Mesh, i)).ToArray();
        Assert.True(Vector3.Normalize(Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0])).Z > 0.99f);
        // An .obj file has no image: the part takes the material of the hull.
        Assert.Same(preview.Find(BowKey, "Bow")!.Material, added.Mesh.Material);

        // The preview is that of the files the game wrote, before and after a write.
        mod.Apply(edits, Decode);
        var after = ModelMod.Open(ModRoot).Preview(BowKey, edits, Decode);
        Assert.Equal(preview.Parts.Select(p => (p.ModelKey, p.Part, p.Added, p.Mesh.TriangleCount)),
            after.Parts.Select(p => (p.ModelKey, p.Part, p.Added, p.Mesh.TriangleCount)));
        Assert.Equal(added.Mesh.Positions, after.Parts.Single(p => p.Added).Mesh.Positions);
    }

    [Fact]
    public void A_preview_draws_a_part_file_with_its_own_image_or_a_material_of_the_ship()
    {
        var mod = ModelMod.Open(ModRoot);
        var own = mod.Preview(BowKey, new ModelModEdits { Parts = [new AddedPart { File = Triangle(), Texture = PartTexture.Own }] }, Decode);
        var material = own.Parts.Single(p => p.Added).Mesh.Material!;
        Assert.NotSame(own.Find(BowKey, "Bow")!.Material, material);

        var ship = mod.Preview(BowKey, new ModelModEdits
        {
            Parts = [new AddedPart { File = Triangle(), Texture = PartTexture.Ship, Material = "PnFMods/Mod/Ship/ship/Ship_DeckHouse.mfm" }],
        }, Decode);
        Assert.Same(ship.Find(BowKey, "Bow_DeckHouse")!.Material, ship.Parts.Single(p => p.Added).Mesh.Material);
    }

    [Fact]
    public void A_preview_reads_the_maps_of_a_ship_material()
    {
        File.WriteAllBytes(Path.Combine(ShipFolder, "Ship_a.dds"), Dds.Encode(Solid(10, 20, 30), DdsFormat.Bgra8, mipmaps: false));
        var mod = ModelMod.Open(ModRoot);
        var preview = mod.Preview(BowKey, new ModelModEdits(), Decode);

        var hull = preview.Find(BowKey, "Bow")!.Material!;
        Assert.Equal("Ship", hull.Name);
        Assert.Equal("Ship_a.dds", hull.TextureKey);
        Assert.Equal([10, 20, 30, 255], hull.BaseColor!.Data.Take(4));
        Assert.Equal((1f, 1f, 1f), hull.BaseColorFactor);
        // Red and green of the normal map are kept and blue is worked out from them.
        Assert.Equal([255, 120, 130, 255], hull.Normal!.Data.Take(4));
        // The game keeps gloss in red and metal in green. The preview reads roughness from green and metal from blue.
        Assert.Equal([200, 255 - 88, 255, 255], hull.MetallicRoughness!.Data.Take(4));

        // A material without a file is drawn grey.
        var house = preview.Find(BowKey, "Bow_DeckHouse")!.Material!;
        Assert.Null(house.BaseColor);
        Assert.NotEqual((1f, 1f, 1f), house.BaseColorFactor);
        Assert.Same(hull, preview.Find("Ship/ship/Ship_Stern", "Stern")!.Material);
    }

    [Fact]
    public void Previews_of_one_view_share_the_materials_of_the_ship()
    {
        File.WriteAllBytes(Path.Combine(ModRoot, "Ship", "gun", "Gun.geometry"), Geometry("BowShape", "Bow_lod1Shape", "Bow_DeckHouseShape"));
        var mod = ModelMod.Open(ModRoot);
        var cache = new ModPreviewCache();
        var first = mod.Preview(BowKey, new ModelModEdits(), Decode, cache);
        var second = mod.Preview(BowKey, new ModelModEdits { Hidden = [ModelModEdits.HiddenKey(BowKey, "Bow")] }, Decode, cache);
        Assert.Same(first.Find(BowKey, "Bow")!.Material, second.Find(BowKey, "Bow")!.Material);

        // Another view drops the materials it does not use, so they are read again when the first view returns.
        mod.Preview("Ship/gun/Gun", new ModelModEdits(), Decode, cache);
        var third = mod.Preview(BowKey, new ModelModEdits(), Decode, cache);
        Assert.NotSame(first.Find(BowKey, "Bow")!.Material, third.Find(BowKey, "Bow")!.Material);
    }

    [Fact]
    public void A_mounted_model_is_previewed_alone()
    {
        string gunGeometry = Path.Combine(ModRoot, "Ship", "gun", "Gun.geometry");
        var mod = ModelMod.Open(ModRoot);
        var missing = mod.Preview("Ship/gun/Gun", new ModelModEdits(), Decode);
        Assert.Equal(["Ship/gun/Gun"], missing.Models);
        Assert.Empty(missing.Model.Parts);
        Assert.Contains(missing.Notes, n => n.StartsWith("Gun is not drawn", StringComparison.Ordinal));

        File.WriteAllBytes(gunGeometry, Geometry("BowShape", "Bow_lod1Shape", "Bow_DeckHouseShape"));
        mod = ModelMod.Open(ModRoot);
        // One part file is modelled on the gun, the other lies in the hull.
        var edits = new ModelModEdits { Parts = [new AddedPart { File = Plate("sight.obj"), Host = "Ship/gun/Gun" }, new AddedPart { File = Plate() }] };
        var gun = mod.Preview("Ship/gun/Gun", edits, Decode);
        Assert.Equal(["Ship/gun/Gun"], gun.Models);
        Assert.Equal(["Bow", "Bow_DeckHouse", null], gun.Parts.Select(p => p.Part));
        Assert.Equal("sight 1", gun.Parts[^1].Mesh.Name);
        Assert.Equal(["plate.obj is not drawn: it goes on Ship_Bow, which this view does not show."], gun.Notes);

        var hull = mod.Preview(BowKey, edits, Decode);
        Assert.Equal("plate 1", Assert.Single(hull.Parts, p => p.Added).Mesh.Name);
        Assert.Equal(["sight.obj is not drawn: it goes on Gun, which this view does not show."], hull.Notes);
    }

    [Fact]
    public void A_preview_names_what_it_cannot_draw()
    {
        // The mesh of the bow is packed and damaged, and the mesh of the deckhouse of the stern is missing.
        var packed = GameGeometry.Load(BowGeometry);
        var buffer = packed.VertexBuffers[packed.FindVertices("BowShape")!.Buffer];
        buffer.Data = [.. "ENCD"u8, .. new byte[12]];
        File.WriteAllBytes(BowGeometry, packed.ToArray());
        File.WriteAllBytes(Path.Combine(ShipFolder, "Ship_Stern.geometry"), Geometry("SternShape", "Stern_lod1Shape"));
        string broken = Path.Combine(_temp, "broken.glb");
        File.WriteAllText(broken, "not a model");

        var mod = ModelMod.Open(ModRoot);
        var edits = new ModelModEdits { Parts = [new AddedPart { File = broken }, new AddedPart { File = Path.Combine(_temp, "absent.obj") }, new AddedPart { File = Plate() }] };
        var preview = mod.Preview(BowKey, edits, Decode);

        Assert.Equal(["Bow_DeckHouse", "Stern", null], preview.Parts.Select(p => p.Part));
        Assert.Contains("1 part is not drawn: the geometry file stores its mesh packed. A packed vertex buffer does not start as the mesh coder writes it.", preview.Notes);
        Assert.Contains("1 part is not drawn: the geometry file has no mesh the app can read for it.", preview.Notes);
        Assert.Contains(preview.Notes, n => n.StartsWith("broken.glb is not drawn: ", StringComparison.Ordinal));
        Assert.Contains(preview.Notes, n => n.StartsWith("absent.obj is not drawn: ", StringComparison.Ordinal));
        Assert.Equal(4, preview.Notes.Count);
    }

    [Fact]
    public void A_preview_draws_a_mesh_the_game_stores_packed()
    {
        var mod = ModelMod.Open(ModRoot);
        var plain = mod.Preview(BowKey, new ModelModEdits(), Decode);

        // The same files with every buffer of the bow packed, in both versions of the layout.
        var geometry = GameGeometry.Load(BowGeometry);
        for (int i = 0; i < geometry.VertexBuffers.Count; i++)
        {
            var vertices = geometry.VertexBuffers[i];
            vertices.Data = MeshPacker.Encoded(MeshPacker.Vertices(vertices.Data, vertices.Stride, i % 2), vertices.Data.Length / vertices.Stride);
        }
        for (int i = 0; i < geometry.IndexBuffers.Count; i++)
        {
            var indices = geometry.IndexBuffers[i];
            var values = Enumerable.Range(0, indices.Data.Length / 2).Select(n => (uint)BitConverter.ToUInt16(indices.Data, n * 2)).ToArray();
            indices.Data = MeshPacker.Encoded(MeshPacker.Indices(values, i % 2), values.Length);
        }
        File.WriteAllBytes(BowGeometry, geometry.ToArray());
        Assert.All(GameGeometry.Load(BowGeometry).VertexBuffers, b => Assert.True(b.Encoded));
        Assert.All(GameGeometry.Load(BowGeometry).IndexBuffers, b => Assert.True(b.Encoded));

        var preview = ModelMod.Open(ModRoot).Preview(BowKey, new ModelModEdits(), Decode);
        Assert.Empty(preview.Notes);
        Assert.Equal(plain.Parts.Select(p => p.Part), preview.Parts.Select(p => p.Part));
        foreach (string part in new[] { "Bow", "Bow_DeckHouse" })
        {
            MeshPart expected = plain.Find(BowKey, part)!, drawn = preview.Find(BowKey, part)!;
            Assert.Equal(expected.Positions, drawn.Positions);
            Assert.Equal(expected.Normals, drawn.Normals);
            Assert.Equal(expected.Uvs, drawn.Uvs);
            MeshCodecTests.AssertSameTriangles(expected.Indices.Select(i => (uint)i).ToList(), drawn.Indices.Select(i => (uint)i).ToList());
        }
        Assert.Equal(new Vector3(1, 3, 10), Position(preview.Find(BowKey, "Bow")!, 2));

        // A packed buffer that ends early: its part is named with the reason and the other parts are drawn.
        var damaged = GameGeometry.Load(BowGeometry);
        var cut = damaged.IndexBuffers[damaged.FindIndices("BowShape")!.Buffer];
        cut.Data = cut.Data[..^4];
        File.WriteAllBytes(BowGeometry, damaged.ToArray());
        preview = ModelMod.Open(ModRoot).Preview(BowKey, new ModelModEdits(), Decode);
        Assert.Equal(["Bow_DeckHouse", "Stern", "Stern_DeckHouse"], preview.Parts.Select(p => p.Part));
        Assert.StartsWith("1 part is not drawn: the geometry file stores its mesh packed. A packed index buffer ", Assert.Single(preview.Notes));
    }

    [Fact]
    public void A_mesh_with_bones_is_not_moved_by_its_node()
    {
        var geometry = GameGeometry.Load(BowGeometry);
        geometry.VertexBuffers[geometry.FindVertices("Bow_DeckHouseShape")!.Buffer].Skinned = true;
        File.WriteAllBytes(BowGeometry, geometry.ToArray());

        var mod = ModelMod.Open(ModRoot);
        Assert.True(mod.Models.Single(m => m.Key == BowKey).Parts[1].Skinned);
        var house = mod.Preview(BowKey, new ModelModEdits(), Decode).Find(BowKey, "Bow_DeckHouse")!;
        // Stored at z = 2 in the coordinates of the model, without the move of the node by (0, 2, -10).
        Assert.Equal(new Vector3(0, 0, -2), Position(house, 0));
        Assert.Equal(new Vector3(1, 1, -2), Position(house, 2));
    }

    [Fact]
    public void Files_outside_the_mod_are_not_deleted_on_the_word_of_the_edits_file()
    {
        string outside = Path.Combine(_temp, "keep.txt");
        File.WriteAllText(outside, "keep");
        string work = Path.Combine(ModRoot, ModelMod.WorkFolder);
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "edits.json"), """{ "Created": ["../../../keep.txt", "../../../../keep.txt"] }""");
        ModelMod.Open(ModRoot).Restore();
        Assert.True(File.Exists(outside));
    }
}
