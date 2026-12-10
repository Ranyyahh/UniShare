using System;
using System.ComponentModel.DataAnnotations;
using System.Web;

namespace UniShare.Models
{
    public class OwnerProfileEditViewModel
    {
        [StringLength(80)] public string Program { get; set; }
        [StringLength(40)] public string YearLevel { get; set; }
        [StringLength(80)] public string Campus { get; set; }
        [StringLength(500)] public string Bio { get; set; }
    }

    public class UpdateStudentProfileViewModel
    {
        [StringLength(80)] public string Program { get; set; }
        [StringLength(40)] public string YearLevel { get; set; }
        [RegularExpression(@"^(?:[A-Za-z]{2,8}-[1-4][A-Za-z]|IRREG)$", ErrorMessage = "Use the format BSIT-4A or IRREG.")]
        [StringLength(40)] public string Section { get; set; }
        [RegularExpression(@"^$|^\d{11}$", ErrorMessage = "Contact number must be 11 digits.")]
        [StringLength(20)] public string Phone { get; set; }
    }

    public class AdminSettingsViewModel
    {
        // Read-only display fields
        public string SchoolEmail { get; set; }
        public string Username { get; set; }

        // Password change (all optional — only applied if NewPassword is filled)
        [DataType(DataType.Password)]
        [Display(Name = "Current Password")]
        public string CurrentPassword { get; set; }

        [StringLength(100, MinimumLength = 8, ErrorMessage = "Min 8 characters")]
        [DataType(DataType.Password)]
        [Display(Name = "New Password")]
        public string NewPassword { get; set; }

        [DataType(DataType.Password)]
        [Display(Name = "Confirm New Password")]
        [Compare("NewPassword", ErrorMessage = "Passwords don't match")]
        public string ConfirmNewPassword { get; set; }
    }

    public class RegisterViewModel
    {
        [Required(ErrorMessage = "Required"), StringLength(60)] public string FirstName { get; set; }
        [Required(ErrorMessage = "Required"), StringLength(60)] public string LastName { get; set; }
        [Required(ErrorMessage = "Required"), EmailAddress(ErrorMessage = "Invalid email"), StringLength(180)] public string SchoolEmail { get; set; }
        [Required(ErrorMessage = "Required"), StringLength(100, MinimumLength = 6, ErrorMessage = "Password must be at least 6 characters"), DataType(DataType.Password)] public string Password { get; set; }
        [Required(ErrorMessage = "Required"), Compare("Password", ErrorMessage = "Passwords don't match"), DataType(DataType.Password), Display(Name = "Confirm password")] public string ConfirmPassword { get; set; }
        [Required(ErrorMessage = "Select your birthdate"), DataType(DataType.Date)] public DateTime? Birthdate { get; set; }
        [Required(ErrorMessage = "Required"), RegularExpression(@"^\+63\d{10}$", ErrorMessage = "Enter +63 followed by 10 digits"), StringLength(13, MinimumLength = 13, ErrorMessage = "Enter +63 followed by 10 digits")] public string Phone { get; set; }
        [Required(ErrorMessage = "Required"), RegularExpression(@"^(?:[A-Za-z]{2,8}-\d[A-Za-z]|[Ii][Rr][Rr][Ee][Gg])$", ErrorMessage = "Use the format BSIT-3D or IRREG"), StringLength(20)] public string Section { get; set; }
        [Required(ErrorMessage = "Required"), RegularExpression(@"^\d{2}-\d{4}$", ErrorMessage = "Use the format 00-0000"), StringLength(7, MinimumLength = 7, ErrorMessage = "Use the format 00-0000")] public string StudentIdNumber { get; set; }
        [Required(ErrorMessage = "Required"), StringLength(80)] public string Program { get; set; }
        [Required(ErrorMessage = "Required"), StringLength(40)] public string YearLevel { get; set; }
        [Required(ErrorMessage = "QCU Student ID required")]
        [Display(Name = "QCU Student ID")]
        public HttpPostedFileBase SchoolIdDocument { get; set; }

        [Required(ErrorMessage = "Registration form (COR) required")]
        [Display(Name = "Certificate of Registration (COR)")]
        public HttpPostedFileBase RegistrationFormDocument { get; set; }
    }

    public class LoginViewModel
    {
        [Required(ErrorMessage = "Email or username is required")]
        [Display(Name = "Email or Username")]
        public string SchoolEmail { get; set; }

        [Required(ErrorMessage = "Password is required"), DataType(DataType.Password)]
        public string Password { get; set; }

        public bool RememberMe { get; set; }
    }

    public class VerificationReviewViewModel
    {
        public string Id { get; set; }
        public string UserId { get; set; }
        public string StudentName { get; set; }
        public string SchoolEmail { get; set; }
        public string StudentIdNumber { get; set; }
        public string Program { get; set; }
        public string YearLevel { get; set; }
        public string Status { get; set; }
        public string ReviewNotes { get; set; }
        public DateTime SubmittedAt { get; set; }
        public string SchoolIdUrl { get; set; }
        public string OneByOneUrl { get; set; }
        public string RegistrationFormUrl { get; set; }
    }

    public class VerificationApplicationViewModel
    {
        [Required, StringLength(40)] public string StudentIdNumber { get; set; }
        [Required, StringLength(80)] public string Program { get; set; }
        [Required, StringLength(40)] public string YearLevel { get; set; }
        [Required] public HttpPostedFileBase SchoolIdFile { get; set; }
        [Required] public HttpPostedFileBase OneByOnePhotoFile { get; set; }
        [Required] public HttpPostedFileBase RegistrationFormFile { get; set; }
    }
}
