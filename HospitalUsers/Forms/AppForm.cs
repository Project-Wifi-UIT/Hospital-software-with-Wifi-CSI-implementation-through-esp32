// Tao khung cua so va mau sac dung chung cho cac man hinh.
// Cac form con dat noi dung vao vung Content.
namespace HospitalUsers.Forms;

// Lop Form co so cung cap bang mau chu dao va thanh khung chung cho cac man hinh.
public partial class AppForm : Form
{
    protected static readonly Color Navy = Color.FromArgb(21, 49, 89);
    protected static readonly Color Blue = Color.FromArgb(0, 108, 239);
    protected static readonly Color Muted = Color.FromArgb(104, 123, 150);
    protected static readonly Color Red = Color.FromArgb(184, 48, 62);

    // Khoi tao bo cuc khung co so tu AppForm.Designer.cs.
    public AppForm()
    {
        InitializeComponent();
    }
}
