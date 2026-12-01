namespace Shiny.MovieConvert;

public class MovieConvertException : Exception
{
    public MovieConvertException(string message, Exception? inner = null) : base(message, inner) { }
}
