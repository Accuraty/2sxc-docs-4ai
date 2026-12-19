namespace AppCode.Data
{
  public partial class Book
  {
    public bool IsLong => Pages > 400;
  }
}
