using HushMusic.Core.Services;
using Xunit;

namespace HushMusic.Core.Tests;

public sealed class VibrancyMatrixTests
{
    private const float Tolerance = 1e-5f;

    [Fact]
    public void Is_the_20_floats_of_a_5_by_4_matrix() =>
        Assert.Equal(20, VibrancyMatrix.Saturation(1.8f).Length);

    [Fact]
    public void Saturation_one_is_the_identity()
    {
        var matrix = VibrancyMatrix.Saturation(1);
        for (var row = 0; row < 5; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                Assert.Equal(row == column ? 1f : 0f, matrix[(row * 4) + column], Tolerance);
            }
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    [InlineData(1.8f)]
    public void Greys_keep_their_value(float saturation)
    {
        var (r, g, b, a) = VibrancyMatrix.Apply(VibrancyMatrix.Saturation(saturation), 0.4f, 0.4f, 0.4f, 1);
        Assert.Equal(0.4f, r, Tolerance);
        Assert.Equal(0.4f, g, Tolerance);
        Assert.Equal(0.4f, b, Tolerance);
        Assert.Equal(1f, a, Tolerance);
    }

    [Fact]
    public void Zero_makes_every_channel_the_luma()
    {
        var (r, g, b, _) = VibrancyMatrix.Apply(VibrancyMatrix.Saturation(0), 1, 0, 0, 1);
        Assert.Equal(0.2126f, r, Tolerance);
        Assert.Equal(0.2126f, g, Tolerance);
        Assert.Equal(0.2126f, b, Tolerance);
    }

    [Fact]
    public void Above_one_moves_a_colour_away_from_its_grey()
    {
        // A muted blue: blue stays the strongest channel and gets stronger, red gets weaker.
        var (r, g, b, a) = VibrancyMatrix.Apply(VibrancyMatrix.Saturation(1.8f), 0.3f, 0.4f, 0.6f, 0.5f);
        Assert.True(b > 0.6f);
        Assert.True(r < 0.3f);
        Assert.True(b > g && g > r);
        Assert.Equal(0.5f, a, Tolerance);
    }

    [Fact]
    public void Inputs_are_rows_and_outputs_are_columns()
    {
        // Only red in: output red comes from element [0, 0], output green from [0, 1] (Direct2D's row-vector order).
        var matrix = VibrancyMatrix.Saturation(1.8f);
        var (r, g, _, _) = VibrancyMatrix.Apply(matrix, 1, 0, 0, 1);
        Assert.Equal(matrix[0], r, Tolerance);
        Assert.Equal(matrix[1], g, Tolerance);
    }
}
