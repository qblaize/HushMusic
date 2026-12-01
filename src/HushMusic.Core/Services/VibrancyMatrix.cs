namespace HushMusic.Core.Services;

/// <summary>
/// Colour matrices for the glass material (Hush Liquid): the 5 x 4 matrix of Direct2D's colour matrix effect, as the
/// 20 floats of <c>D2D1_MATRIX_5X4_F</c> in memory order.
/// </summary>
/// <remarks>
/// Direct2D multiplies a row vector by the matrix: <c>[R G B A 1] x M</c>. Rows are the inputs (R, G, B, A, then a constant
/// offset), columns the outputs (R, G, B, A); element <c>[row * 4 + column]</c>.
/// </remarks>
public static class VibrancyMatrix
{
    public const int Length = 20;

    // Rec. 709 luma: the grey a colour keeps when its saturation changes.
    private const float LumaR = 0.2126f;
    private const float LumaG = 0.7152f;
    private const float LumaB = 0.0722f;

    /// <summary>
    /// Scales saturation by <paramref name="saturation"/> around each colour's own luma: 0 is greyscale, 1 leaves the
    /// colour as it is, above 1 makes it more vivid (what keeps colours lively behind frosted glass). Greys and alpha are
    /// left as they are.
    /// </summary>
    public static float[] Saturation(float saturation)
    {
        var s = saturation;
        var keep = 1 - s;
        float[] luma = [LumaR, LumaG, LumaB];
        var matrix = new float[Length];
        for (var input = 0; input < 3; input++)
        {
            for (var output = 0; output < 3; output++)
            {
                matrix[(input * 4) + output] = (luma[input] * keep) + (input == output ? s : 0);
            }
        }

        // Alpha passes through; no offset.
        matrix[(3 * 4) + 3] = 1;
        return matrix;
    }

    /// <summary>Applies <paramref name="matrix"/> to a straight (not premultiplied) colour with channels in 0..1.</summary>
    public static (float R, float G, float B, float A) Apply(float[] matrix, float r, float g, float b, float a)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Length != Length)
        {
            throw new ArgumentException($"A 5 x 4 matrix has {Length} elements.", nameof(matrix));
        }

        float[] input = [r, g, b, a, 1];
        var output = new float[4];
        for (var column = 0; column < 4; column++)
        {
            for (var row = 0; row < 5; row++)
            {
                output[column] += input[row] * matrix[(row * 4) + column];
            }
        }

        return (output[0], output[1], output[2], output[3]);
    }
}
