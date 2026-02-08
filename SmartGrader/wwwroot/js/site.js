function copyToClipboard(text) 
{
    navigator.clipboard.writeText(text)
        .then(() => 
        {
            // Show Bootstrap toast
            const toastEl = document.getElementById('copyToast');
            if(toastEl)
            {
                const toast = new bootstrap.Toast(toastEl);
                toast.show();
            }
            else
            {
                console.log("Copied to clipboard: ", text);
            }
        })
        .catch(err => 
        {
            console.error("Failed to copy: ", err);
        });
}

function createToast(header, message)
{
    const toastContainer = document.getElementById('toastContainer');
    if(!toastContainer) return;
    
    if(!message)
    {
        message = header;
        header = 'Alert';
    }
    
    const toastEl = document.createElement('div');
    toastEl.className = 'toast text-body';
    toastEl.setAttribute('role', 'alert');
    toastEl.setAttribute('aria-live', 'assertive');
    toastEl.setAttribute('aria-atomic', 'true');
    toastEl.innerHTML = `
        <div class="toast-header">
            <strong class="me-auto">${header}</strong>
            <button type="button" class="btn-close" data-bs-dismiss="toast" aria-label="Close"></button>
        </div>
        <div class="toast-body">
            ${message}
        </div>
    `;
    
    toastContainer.appendChild(toastEl);
    const toast = new bootstrap.Toast(toastEl);
    toast.show();
    
    toastEl.addEventListener('hidden.bs.toast', () => {
        toastEl.remove();
    });
}

function downloadBase64File(contentType, base64Data, fileName) 
{
    const link = document.createElement("a");
    link.href = `data:${contentType};base64,${base64Data}`;
    link.download = fileName;
    link.click();
}
