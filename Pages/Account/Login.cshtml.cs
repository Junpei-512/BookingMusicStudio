using System.ComponentModel.DataAnnotations;
using BookingMusicStudio.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BookingMusicStudio.Pages.Account;

public sealed class LoginModel(
    SignInManager<ApplicationUser> signInManager,
    UserManager<ApplicationUser> userManager) : PageModel
{
    [BindProperty]
    public LoginInput Input { get; set; } = new();
    [BindProperty]
    public string? ReturnUrl { get; set; }

    public void OnGet(string? returnUrl = null) => ReturnUrl = returnUrl;

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
            return Page();

        var user = await userManager.FindByEmailAsync(Input.Email);
        if (user?.IsSuspended == true)
        {
            ModelState.AddModelError(string.Empty, "このアカウントは現在ご利用いただけません。");
            return Page();
        }

        var result = await signInManager.PasswordSignInAsync(
            Input.Email, Input.Password, Input.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
            return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : Url.Page("/Index")!);
        if (result.IsLockedOut)
            ModelState.AddModelError(string.Empty, "ログインに5回失敗したため、15分間ロックされています。");
        else
            ModelState.AddModelError(string.Empty, "メールアドレスまたはパスワードが正しくありません。");
        return Page();
    }

    public sealed class LoginInput
    {
        [Required(ErrorMessage = "メールアドレスを入力してください")]
        [EmailAddress(ErrorMessage = "有効なメールアドレスを入力してください")]
        public string Email { get; set; } = "";

        [Required(ErrorMessage = "パスワードを入力してください")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = "";

        public bool RememberMe { get; set; }
    }
}
