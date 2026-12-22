namespace WebBlog.Api.Shared;

/// <summary>Actor của request hiện tại, dựng từ principal đã xác thực.</summary>
public interface ICurrentActor
{
    Actor Value { get; }
}
