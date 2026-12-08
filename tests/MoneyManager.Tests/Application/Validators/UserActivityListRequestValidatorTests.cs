using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class UserActivityListRequestValidatorTests
{
    private readonly UserActivityListRequestValidator _validator = new();

    [Theory]
    [InlineData(null)]
    [InlineData("all")]
    [InlineData("last30")]
    [InlineData("30to45")]
    [InlineData("45to60")]
    [InlineData("over60")]
    [InlineData("noRecord")]
    [InlineData("finalNoticeSent")]
    public void Validate_WithKnownRangeAndDefaults_ShouldBeValid(string? range)
    {
        // Act
        var result = _validator.Validate(new UserActivityListRequestDto { Range = range, Search = "Ana" });

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("over45")]
    [InlineData("ALL")]
    [InlineData("finalnoticesent")]
    [InlineData("")]
    public void Validate_WithUnknownRange_ShouldBeInvalid(string range)
    {
        // Act
        var result = _validator.Validate(new UserActivityListRequestDto { Range = range });

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(UserActivityListRequestDto.Range), error.PropertyName);
    }

    [Theory]
    [InlineData(0, 20, nameof(UserActivityListRequestDto.Page))]
    [InlineData(-1, 20, nameof(UserActivityListRequestDto.Page))]
    [InlineData(1, 0, nameof(UserActivityListRequestDto.PageSize))]
    [InlineData(1, 101, nameof(UserActivityListRequestDto.PageSize))]
    public void Validate_WithInvalidPaging_ShouldBeInvalid(int page, int pageSize, string property)
    {
        // Act
        var result = _validator.Validate(new UserActivityListRequestDto { Page = page, PageSize = pageSize });

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal(property, error.PropertyName);
    }

    [Fact]
    public void Validate_WithPageSizeAtLimitAndPageBeyondEnd_ShouldBeValid()
    {
        // Act — página além do fim é válida: devolve lista vazia
        var result = _validator.Validate(new UserActivityListRequestDto { Page = 999, PageSize = 100 });

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_WithSearchLongerThanLimit_ShouldBeInvalid()
    {
        // Act
        var result = _validator.Validate(new UserActivityListRequestDto { Search = new string('a', 101) });

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(UserActivityListRequestDto.Search), error.PropertyName);
    }
}
