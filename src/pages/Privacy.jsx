import { Link } from 'react-router-dom';

// Nội dung phải khớp với dữ liệu hệ thống thật sự lưu. Thêm dữ liệu mới thì sửa cả trang này.
function Privacy() {
  return (
    <main className="main-content">
      <div className="container">
        <section className="page-header">
          <h1>🔒 Chính sách riêng tư</h1>
          <p className="subtitle">Cập nhật ngày 02/01/2027</p>
        </section>

        <div className="about-content fade-in">
          <p>
            DevDiary là blog học lập trình do một nhóm sinh viên làm cho đồ án môn học.
            Trang này cho biết chúng tôi lưu những gì và dùng vào việc gì.
          </p>

          <h2>Dữ liệu chúng tôi lưu</h2>
          <ul>
            <li><strong>Tài khoản:</strong> email, tên hiển thị và mật khẩu đã băm. Không ai đọc được mật khẩu gốc của bạn.</li>
            <li><strong>Hồ sơ:</strong> năm sinh, địa chỉ, số điện thoại, chỉ khi bạn tự điền.</li>
            <li><strong>Nội dung:</strong> bài viết, ảnh và bình luận bạn đăng.</li>
            <li><strong>Liên hệ:</strong> tên, email và nội dung bạn gửi qua trang Liên hệ.</li>
            <li><strong>Giao dịch Premium:</strong> mã đơn, số tiền, thời gian và trạng thái. Chúng tôi không nhận và không lưu số thẻ.</li>
          </ul>

          <h2>Khi bạn đăng nhập bằng Google</h2>
          <p>
            Google gửi cho chúng tôi email, tên và mã định danh tài khoản Google của bạn.
            Chúng tôi chỉ dùng để tạo tài khoản và đăng nhập, không truy cập Gmail, Drive hay danh bạ,
            và không bán hoặc dùng dữ liệu này để quảng cáo.
          </p>

          <h2>Dịch vụ bên ngoài</h2>
          <ul>
            <li><strong>Google:</strong> đăng nhập, gửi email xác minh và phông chữ của trang.</li>
            <li><strong>VNPAY:</strong> xử lý thanh toán, nhận mã đơn, số tiền và địa chỉ IP của bạn. Website đang dùng môi trường thử nghiệm, không thu tiền thật.</li>
            <li><strong>Microsoft Azure:</strong> máy chủ chạy website và lưu dữ liệu.</li>
          </ul>

          <h2>Cookie</h2>
          <p>
            Chúng tôi dùng cookie để giữ phiên đăng nhập và chống giả mạo yêu cầu. Trình duyệt cũng nhớ tạm
            thông tin hiển thị của tài khoản. Chúng tôi không dùng cookie quảng cáo.
          </p>

          <h2>Quyền của bạn</h2>
          <p>
            Bạn có thể sửa hồ sơ và gỡ liên kết Google trong trang <Link to="/account">Tài khoản</Link>.
            Muốn xem hoặc xóa dữ liệu của mình, hãy gửi yêu cầu qua trang <Link to="/contact">Liên hệ</Link>.
          </p>
        </div>
      </div>
    </main>
  );
}

export default Privacy;
